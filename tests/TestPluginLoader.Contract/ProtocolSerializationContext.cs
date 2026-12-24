using MemoryPack;
using TestPluginLoader.Contract.Errors;
using TestPluginLoader.Contract.Models;

namespace TestPluginLoader.Contract;

[MemoryPackSerializable<string>]
[MemoryPackSerializable<PluginManifest>]
[MemoryPackSerializable<InstalledPlugin>]
[MemoryPackSerializable<InstallProgress>]
[MemoryPackSerializable<StrategyRequest>]
[MemoryPackSerializable<StrategyStarted>]
[MemoryPackSerializable<TestPluginLoaderError>]
[MemoryPackSerializable<LoaderResult<StrategyStarted>>]
[MemoryPackSerializable<ProtocolValues>(FormatterType = typeof(ProtocolValuesFormatter))]
[MemoryPackSerializable<int?>(FormatterType = typeof(MemoryPack.Formatters.NullableFormatter<int>))]
[MemoryPackSerializable<System.Numerics.BigInteger>(
    FormatterType = typeof(Revolbeat.Plum.Core.Serialization.PlumBigIntegerFormatter)
)]
[MemoryPackSerializable<List<PluginManifest>>]
[MemoryPackSerializable<Dictionary<string, List<int>>>]
[MemoryPackSerializable<List<int>>]
[MemoryPackSerializable<DateTime>]
[MemoryPackSerializable<DateTimeOffset>]
[MemoryPackSerializable<DateOnly>]
[MemoryPackSerializable<TimeOnly>]
[MemoryPackSerializable<TimeSpan>]
[MemoryPackSerializable<Guid>]
[MemoryPackSerializable<decimal>]
[MemoryPackSerializable<Half>]
[MemoryPackSerializable<Int128>]
[MemoryPackSerializable<UInt128>]
[MemoryPackSerializable<byte[]>]
[MemoryPackSerializable<int>]
public partial class ProtocolSerializationContext : MemoryPackSerializerContext;
