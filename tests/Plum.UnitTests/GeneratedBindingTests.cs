using System.Buffers.Binary;
using System.Numerics;
using MemoryPack;
using NUnit.Framework;
using Polyester;
using Revolbeat.Plum.Core.Rpc;
using TestPluginLoader.Contract;
using TestPluginLoader.Contract.Models;

namespace Plum.UnitTests;

internal sealed partial class GeneratedBindingTestClient : ITestPluginClient
{
    public int Calls;

    public Task<InstalledPlugin> InstallAsync(
        PluginManifest plugin,
        CancellationToken cancellationToken = default
    )
    {
        Calls++;
        return Task.FromResult(new InstalledPlugin(plugin.Id, "directory"));
    }

    public Task<LoaderResult<StrategyStarted>> StartStrategyAsync(
        StrategyRequest request,
        CancellationToken cancellationToken = default
    ) =>
        Task.FromResult(
            LoaderResult<StrategyStarted>.Success(new(request.PluginId, request.StrategyId))
        );

    public ValueTask<ProtocolValues> EchoValuesAsync(
        ProtocolValues values,
        CancellationToken cancellationToken = default
    ) => ValueTask.FromResult(values);

    public ValueTask<int> BenchmarkLengthAsync(
        byte[] payload,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(payload.Length);

    public ValueTask<int> GetBenchmarkProbeEntriesAsync() => ValueTask.FromResult(0);
}

public sealed class GeneratedBindingTests
{
    [Test]
    public async Task GeneratedDispatcherRejectsMalformedPayloadAndUnknownOperations()
    {
        GeneratedBindingTestClient client = new();
        PlumDispatch dispatch = ITestPluginClientBindings.Instance.CreateClientDispatcher(client);
        PlumRpcResult<ReadOnlyMemory<byte>> malformed = await dispatch(
            1,
            new byte[] { 255 },
            default
        );
        Assert.That(
            ((Failure<PlumRpcError>)malformed.Value).Error.Code,
            Is.EqualTo(PlumRpcFaultCode.InvalidPayload)
        );
        ProtocolSerializationContext context = new();
        byte[] valid = MemoryPackSerializer.Serialize(
            new PluginManifest("id", "name"),
            context.GetTypeInfo<PluginManifest>()
        );
        PlumRpcResult<ReadOnlyMemory<byte>> trailing = await dispatch(
            1,
            PlumPayload.Pack(valid, []),
            default
        );
        Assert.That(
            ((Failure<PlumRpcError>)trailing.Value).Error.Code,
            Is.EqualTo(PlumRpcFaultCode.InvalidPayload)
        );
        PlumRpcResult<ReadOnlyMemory<byte>> insideSegment = await dispatch(
            1,
            PlumPayload.Pack(valid.Concat(new byte[] { 1 }).ToArray()),
            default
        );
        Assert.That(
            ((Failure<PlumRpcError>)insideSegment.Value).Error.Code,
            Is.EqualTo(PlumRpcFaultCode.InvalidPayload)
        );
        PlumRpcResult<ReadOnlyMemory<byte>> unknown = await dispatch(999, default, default);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                ((Failure<PlumRpcError>)unknown.Value).Error.Code,
                Is.EqualTo(PlumRpcFaultCode.UnknownOperation)
            );
            Assert.That(client.Calls, Is.Zero);
        }

        PlumRpcResult<ReadOnlyMemory<byte>> accepted = await dispatch(
            1,
            PlumPayload.Pack(valid),
            default
        );
        using (Assert.EnterMultipleScope())
        {
            Assert.That(accepted.IsSuccessful, Is.True);
            Assert.That(client.Calls, Is.EqualTo(1));
        }
    }

    [Test]
    public void BigIntegerCompatibilityFormatterWritesOnlyInitializedValueBytes()
    {
        ProtocolSerializationContext context = new();
        foreach (
            BigInteger value in new BigInteger[]
            {
                0,
                1,
                -1,
                BigInteger.One << 256,
                -(BigInteger.One << 4096),
            }
        )
        {
            byte[] encoded = MemoryPackSerializer.Serialize(
                value,
                context.GetTypeInfo<BigInteger>()
            );
            byte[] expected = value.ToByteArray();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(encoded, Has.Length.EqualTo(sizeof(int) + expected.Length));
                Assert.That(
                    BinaryPrimitives.ReadInt32LittleEndian(encoded),
                    Is.EqualTo(expected.Length)
                );
                Assert.That(encoded.AsSpan(sizeof(int)).ToArray(), Is.EqualTo(expected));
                Assert.That(
                    MemoryPackSerializer.Deserialize(encoded, context.GetTypeInfo<BigInteger>()),
                    Is.EqualTo(value)
                );
            }
        }
    }
}
