using System.Numerics;
using MemoryPack;

namespace TestPluginLoader.Contract.Models;

[MemoryPackable]
public sealed partial class ProtocolValues
{
    [MemoryPackOrder(0)]
    public List<PluginManifest> Plugins { get; set; } = [];

    [MemoryPackOrder(1)]
    public Dictionary<string, List<int>> Counts { get; set; } = [];

    [MemoryPackOrder(2)]
    public DateTime Timestamp { get; set; }

    [MemoryPackOrder(3)]
    public DateTimeOffset Instant { get; set; }

    [MemoryPackOrder(4)]
    public DateOnly Date { get; set; }

    [MemoryPackOrder(5)]
    public TimeOnly Time { get; set; }

    [MemoryPackOrder(6)]
    public TimeSpan Duration { get; set; }

    [MemoryPackOrder(7)]
    public Guid Id { get; set; }

    [MemoryPackOrder(8)]
    public decimal Amount { get; set; }

    [MemoryPackOrder(9)]
    public Half Fraction { get; set; }

    [MemoryPackOrder(10)]
    public Int128 Signed { get; set; }

    [MemoryPackOrder(11)]
    public UInt128 Unsigned { get; set; }

    [MemoryPackOrder(12)]
    public BigInteger Large { get; set; }

    [MemoryPackOrder(13)]
    public int? Optional { get; set; }

    [MemoryPackOrder(14)]
    public string? Text { get; set; }

    [MemoryPackOrder(15)]
    public byte[] Bytes { get; set; } = [];
}
