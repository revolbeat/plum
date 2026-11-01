using NUnit.Framework;
using Polyester;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Core.Rpc;

namespace Plum.UnitTests;

public sealed class RpcTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private sealed class Pair : IAsyncDisposable
    {
        public PlumNativePeer Host { get; } = PlumNativePeer.CreateHost(Manifests.Create());
        public PlumNativePeer Loader { get; }

        public Pair() => Loader = PlumNativePeer.Accept(Host.Endpoint, Manifests.Create());

        public async Task Open()
        {
            Host.Start(Loader.Endpoint);
            await Task.WhenAll(Host.Ready, Loader.Ready).WaitAsync(Deadline);
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            await Loader.DisposeAsync();
        }
    }

    private static ValueTask<PlumRpcResult<ReadOnlyMemory<byte>>> Echo(
        uint operation,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellation
    ) => ValueTask.FromResult(PlumRpcResult<ReadOnlyMemory<byte>>.Success(payload));

    [Test]
    public async Task CorrelatesConcurrentOutOfOrderAndReverseCalls()
    {
        await using Pair pair = new();
        await pair.Open();
        await using PlumRpcEndpoint host = new(pair.Host, Echo);
        PlumRpcEndpoint? reverse = null;
        await using PlumRpcEndpoint loader = new(
            pair.Loader,
            async (operation, payload, cancellation) =>
            {
                await Task.Delay(payload.Span[0] % 5, cancellation);
                return await (reverse ?? throw new InvalidOperationException()).InvokeAsync(
                    operation,
                    payload,
                    cancellation
                );
            }
        );
        reverse = loader;
        Task<PlumRpcResult<ReadOnlyMemory<byte>>>[] calls = Enumerable
            .Range(1, 32)
            .Select(value => host.InvokeAsync(1, new byte[] { (byte)value }).AsTask())
            .ToArray();
        PlumRpcResult<ReadOnlyMemory<byte>>[] results = await Task.WhenAll(calls)
            .WaitAsync(Deadline);
        for (int index = 0; index < results.Length; index++)
        {
            Assert.That(results[index].Value, Is.TypeOf<Success<ReadOnlyMemory<byte>>>());
            Assert.That(
                ((Success<ReadOnlyMemory<byte>>)results[index].Value).Value.ToArray(),
                Is.EqualTo(new byte[] { (byte)(index + 1) })
            );
        }
    }

    [Test]
    public async Task CancellationStopsLocalWaitAndCancelsRemoteHandler()
    {
        await using Pair pair = new();
        await pair.Open();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource canceled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PlumRpcEndpoint host = new(pair.Host, Echo);
        await using PlumRpcEndpoint loader = new(
            pair.Loader,
            async (operation, payload, cancellation) =>
            {
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellation);
                }
                catch (OperationCanceledException)
                {
                    canceled.TrySetResult();
                    throw;
                }
                return PlumRpcResult<ReadOnlyMemory<byte>>.Success(payload);
            }
        );
        using CancellationTokenSource source = new();
        Task<PlumRpcResult<ReadOnlyMemory<byte>>> call = host.InvokeAsync(1, default, source.Token)
            .AsTask();
        await entered.Task.WaitAsync(Deadline);
        source.Cancel();
        OperationCanceledException? exception = Assert.CatchAsync<OperationCanceledException>(
            async () =>
                await call.WaitAsync(Deadline)
        );
        Assert.That(exception, Is.Not.Null);
        Assert.That(exception.CancellationToken, Is.EqualTo(source.Token));
        await canceled.Task.WaitAsync(Deadline);
    }

    [Test]
    public async Task PreCanceledCallDoesNotDispatchAndCapacityReturnsBusy()
    {
        await using Pair pair = new();
        await pair.Open();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int dispatches = 0;
        await using PlumRpcEndpoint host = new(pair.Host, Echo, maxCalls: 1);
        await using PlumRpcEndpoint loader = new(
            pair.Loader,
            async (operation, payload, cancellation) =>
            {
                Interlocked.Increment(ref dispatches);
                entered.TrySetResult();
                await release.Task;
                return PlumRpcResult<ReadOnlyMemory<byte>>.Success(payload);
            }
        );
        using CancellationTokenSource source = new();
        source.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await host.InvokeAsync(1, default, source.Token)
        );
        Task<PlumRpcResult<ReadOnlyMemory<byte>>> admitted = host.InvokeAsync(1, default).AsTask();
        try
        {
            await entered.Task.WaitAsync(Deadline);
            PlumRpcResult<ReadOnlyMemory<byte>> busy = await host.InvokeAsync(1, default);
            Assert.That(busy.Value, Is.TypeOf<Failure<PlumRpcError>>());
            Assert.That(
                ((Failure<PlumRpcError>)busy.Value).Error.Code,
                Is.EqualTo(PlumRpcFaultCode.Busy)
            );
            Assert.That(dispatches, Is.EqualTo(1));
        }
        finally
        {
            release.TrySetResult();
        }
        Assert.That((await admitted.WaitAsync(Deadline)).IsSuccessful, Is.True);
    }

    [Test]
    public async Task HandlerFaultIsSanitizedAndClosedPeerCompletesPendingCall()
    {
        await using Pair pair = new();
        await pair.Open();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PlumRpcEndpoint host = new(pair.Host, Echo);
        await using PlumRpcEndpoint loader = new(
            pair.Loader,
            async (operation, payload, cancellation) =>
            {
                if (operation == 1)
                    throw new InvalidOperationException("private diagnostic");
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellation);
                return PlumRpcResult<ReadOnlyMemory<byte>>.Success(payload);
            }
        );
        PlumRpcResult<ReadOnlyMemory<byte>> failed = await host.InvokeAsync(1, default)
            .AsTask()
            .WaitAsync(Deadline);
        Assert.That(failed.Value, Is.TypeOf<Failure<PlumRpcError>>());
        PlumRpcError error = ((Failure<PlumRpcError>)failed.Value).Error;
        Assert.That(error.Code, Is.EqualTo(PlumRpcFaultCode.RemoteFailure));
        Assert.That(error.Detail, Does.Not.Contain("private diagnostic"));
        Task<PlumRpcResult<ReadOnlyMemory<byte>>> pending = host.InvokeAsync(2, default).AsTask();
        await entered.Task.WaitAsync(Deadline);
        await pair.Loader.DisposeAsync();
        PlumRpcResult<ReadOnlyMemory<byte>> closed = await pending.WaitAsync(Deadline);
        Assert.That(
            ((Failure<PlumRpcError>)closed.Value).Error.Code,
            Is.EqualTo(PlumRpcFaultCode.Closed)
        );
    }

    [Test]
    public async Task RequestQueueLeavesCapacityForCompletionsAndCancellation()
    {
        PlumBridgeLimits limits = new()
        {
            MaxFrameBytes = 256,
            MaxQueuedFrames = 4,
            MaxQueuedBytes = 1024,
        };
        await using PlumNativePeer host = PlumNativePeer.CreateHost(Manifests.Create(), limits);
        await using PlumNativePeer loader = PlumNativePeer.Accept(
            host.Endpoint,
            Manifests.Create(),
            limits
        );
        host.Start(loader.Endpoint);
        await Task.WhenAll(host.Ready, loader.Ready).WaitAsync(Deadline);
        loader.EnableRpcQueues();
        Assert.That(
            host.TrySend(new(PlumFrameKind.Request, host.Endpoint.SessionId, 1, 1)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        Assert.That(
            host.TrySend(new(PlumFrameKind.Request, host.Endpoint.SessionId, 2, 1)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        Assert.That(
            host.TrySend(new(PlumFrameKind.Request, host.Endpoint.SessionId, 3, 1)),
            Is.EqualTo(PlumNativeStatus.Busy)
        );
        Assert.That(
            host.TrySend(new(PlumFrameKind.Response, host.Endpoint.SessionId, 5)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        Assert.That(
            host.TrySend(new(PlumFrameKind.Cancel, host.Endpoint.SessionId, 1)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        Assert.That((await loader.ReadAsync()).RequestId, Is.EqualTo(1));
        Assert.That((await loader.ReadAsync()).RequestId, Is.EqualTo(2));
        Assert.That((await loader.ReadAsync()).Kind, Is.EqualTo(PlumFrameKind.Response));
        Assert.That((await loader.ReadAsync()).Kind, Is.EqualTo(PlumFrameKind.Cancel));
    }

    [Test]
    public async Task LoaderActivationMustCompleteBeforeHandshakeOpens()
    {
        TaskCompletionSource activation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PlumNativePeer host = PlumNativePeer.CreateHost(Manifests.Create());
        await using PlumNativePeer loader = PlumNativePeer.Accept(
            host.Endpoint,
            Manifests.Create(),
            activation: activation.Task
        );
        host.Start(loader.Endpoint);
        Assert.That(host.Ready.IsCompleted, Is.False);
        activation.TrySetResult();
        await Task.WhenAll(host.Ready, loader.Ready).WaitAsync(Deadline);
        Assert.That(host.IsOpen && loader.IsOpen, Is.True);
    }

    [Test]
    public async Task LoaderActivationFailureClosesHandshakeWithoutOpening()
    {
        TaskCompletionSource activation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PlumNativePeer host = PlumNativePeer.CreateHost(Manifests.Create());
        await using PlumNativePeer loader = PlumNativePeer.Accept(
            host.Endpoint,
            Manifests.Create(),
            activation: activation.Task
        );
        host.Start(loader.Endpoint);
        activation.TrySetException(new InvalidOperationException("activation failed"));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await loader.Ready.WaitAsync(Deadline)
        );
        Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await host.Ready.WaitAsync(Deadline)
        );
        Assert.That(host.IsOpen || loader.IsOpen, Is.False);
    }

    [Test]
    public void PayloadSegmentsRejectTruncationAndTrailingData()
    {
        byte[] payload = PlumPayload.Pack(new byte[] { 1, 2 }, []);
        PlumPayloadReader reader = new(payload);
        Assert.That(reader.Read().ToArray(), Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(reader.Read().IsEmpty, Is.True);
        reader.EnsureEnd();
        Assert.Throws<PlumProtocolException>(() => ReadPayload(new byte[] { 255, 255, 255, 255 }));
        Assert.Throws<PlumProtocolException>(() => ReadPayload(new byte[] { 0, 0, 0, 0, 1 }));
    }

    private static void ReadPayload(byte[] bytes)
    {
        PlumPayloadReader reader = new(bytes);
        reader.Read();
        reader.EnsureEnd();
    }
}
