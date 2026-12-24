using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
        public PlumNativePeer Host { get; }
        public PlumNativePeer Loader { get; }
        public RequestCapture? Capture { get; }

        public Pair(PlumBridgeLimits? loaderLimits = null, bool captureRequests = false)
        {
            Host = PlumNativePeer.CreateHost(Manifests.Create());
            Loader = PlumNativePeer.Accept(Host.Endpoint, Manifests.Create(), loaderLimits);
            if (captureRequests)
                Capture = new(Loader.Endpoint);
        }

        public async Task Open()
        {
            Host.Start(Capture?.Endpoint ?? Loader.Endpoint);
            await Task.WhenAll(Host.Ready, Loader.Ready).WaitAsync(Deadline);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Host.DisposeAsync();
                await Loader.DisposeAsync();
            }
            finally
            {
                Capture?.Dispose();
            }
        }
    }

    private sealed class RequestCapture : IDisposable
    {
        private readonly GCHandle _handle;
        private readonly PlumNativeEndpoint _forward;

        public PlumNativeEndpoint Endpoint { get; }
        public ConcurrentQueue<byte[]> Requests { get; } = new();
        public int RejectNextRequest;

        public unsafe RequestCapture(PlumNativeEndpoint forward)
        {
            _forward = forward;
            _handle = GCHandle.Alloc(this);
            forward.Cookie = (nuint)GCHandle.ToIntPtr(_handle);
            forward.Receive = (nint)(delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)&Receive;
            Endpoint = forward;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static unsafe int Receive(nuint cookie, byte* bytes, uint length)
        {
            try
            {
                RequestCapture capture = (RequestCapture)GCHandle.FromIntPtr((nint)cookie).Target!;
                if (length >= PlumFrame.HeaderSize && bytes[6] == (byte)PlumFrameKind.Request)
                {
                    capture.Requests.Enqueue(new ReadOnlySpan<byte>(bytes, (int)length).ToArray());
                    if (Interlocked.Exchange(ref capture.RejectNextRequest, 0) != 0)
                        return (int)PlumNativeStatus.Busy;
                }
                PlumNativeEndpoint forward = capture._forward;
                return ((delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)forward.Receive)(
                    forward.Cookie,
                    bytes,
                    length
                );
            }
            catch (Exception)
            {
                return (int)PlumNativeStatus.InternalFailure;
            }
        }

        public void Dispose() => _handle.Free();
    }

    private static ValueTask<PlumRpcResult<ReadOnlyMemory<byte>>> Echo(
        uint operation,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellation
    ) => ValueTask.FromResult(PlumRpcResult<ReadOnlyMemory<byte>>.Success(payload));

    [TestCase("NoArguments")]
    [TestCase("EmptyAndMultipleArguments")]
    [TestCase("ExactNegotiatedLimit")]
    public async Task SegmentedRequestMatchesLegacyWireBytes(string shape)
    {
        const int limit = 256;
        await using Pair pair = new(new() { MaxFrameBytes = limit }, captureRequests: true);
        await pair.Open();
        await using PlumRpcEndpoint host = new(pair.Host, Echo);
        await using PlumRpcEndpoint loader = new(pair.Loader, Echo);
        byte[][] segments = shape switch
        {
            "NoArguments" => [],
            "EmptyAndMultipleArguments" =>
            [
                [],
                [1, 2, 255],
                [],
                [128],
            ],
            _ =>
            [
                [],
                new byte[limit - PlumFrame.HeaderSize - 2 * sizeof(uint)],
            ],
        };
        byte[] legacyPayload = PlumPayload.Pack(segments);
        byte[] expected = new PlumFrame(
            PlumFrameKind.Request,
            pair.Host.Endpoint.SessionId,
            1,
            42,
            Payload: legacyPayload
        ).Encode(limit);
        if (shape == "ExactNegotiatedLimit")
            Assert.That(expected, Has.Length.EqualTo(limit));

        PlumRpcResult<ReadOnlyMemory<byte>> result = await host.InvokeSegmentsAsync(42, segments)
            .AsTask()
            .WaitAsync(Deadline);
        Assert.That(pair.Capture!.Requests.Single(), Is.EqualTo(expected));
        Assert.That(
            ((Success<ReadOnlyMemory<byte>>)result.Value).Value.ToArray(),
            Is.EqualTo(legacyPayload)
        );
    }

    [Test]
    public async Task SegmentedOversizeSendsNothingAndLeavesCapacity()
    {
        const int limit = 256;
        await using Pair pair = new(new() { MaxFrameBytes = limit }, captureRequests: true);
        await pair.Open();
        await using PlumRpcEndpoint host = new(pair.Host, Echo, maxCalls: 1);
        await using PlumRpcEndpoint loader = new(pair.Loader, Echo);
        byte[][] oversize = [new byte[limit - PlumFrame.HeaderSize - sizeof(uint) + 1]];
        PlumRpcResult<ReadOnlyMemory<byte>> result = await host.InvokeSegmentsAsync(1, oversize);
        Assert.That(
            ((Failure<PlumRpcError>)result.Value).Error.Code,
            Is.EqualTo(PlumRpcFaultCode.SerializationFailure)
        );
        Assert.That(pair.Capture!.Requests, Is.Empty);
        PlumRpcResult<ReadOnlyMemory<byte>> recovered = await host.InvokeSegmentsAsync(1, [])
            .AsTask()
            .WaitAsync(Deadline);
        Assert.That(recovered.IsSuccessful, Is.True);
        Assert.That(
            PlumFrame
                .Decode(pair.Capture.Requests.Single(), pair.Host.Endpoint.SessionId, limit)
                .RequestId,
            Is.EqualTo(1)
        );
    }

    [Test]
    public async Task SegmentedNativeBusyReleasesPendingCapacity()
    {
        await using Pair pair = new(captureRequests: true);
        await pair.Open();
        await using PlumRpcEndpoint host = new(pair.Host, Echo, maxCalls: 1);
        await using PlumRpcEndpoint loader = new(pair.Loader, Echo);
        pair.Capture!.RejectNextRequest = 1;
        using CancellationTokenSource cancellation = new();
        PlumRpcResult<ReadOnlyMemory<byte>> rejected = await host.InvokeSegmentsAsync(
                1,
                [
                    [1],
                ],
                cancellation.Token
            )
            .AsTask()
            .WaitAsync(Deadline);
        Assert.That(
            ((Failure<PlumRpcError>)rejected.Value).Error.Code,
            Is.EqualTo(PlumRpcFaultCode.Busy)
        );
        cancellation.Cancel();
        PlumRpcResult<ReadOnlyMemory<byte>> recovered = await host.InvokeSegmentsAsync(
                1,
                [
                    [2],
                ]
            )
            .AsTask()
            .WaitAsync(Deadline);
        Assert.That(recovered.IsSuccessful, Is.True);
        Assert.That(pair.Capture.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ConcurrentRawAndSegmentedSubmissionsShareWireOrder()
    {
        await using Pair pair = new(captureRequests: true);
        await pair.Open();
        await using PlumRpcEndpoint host = new(pair.Host, Echo);
        await using PlumRpcEndpoint loader = new(pair.Loader, Echo);
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<PlumRpcResult<ReadOnlyMemory<byte>>>[] calls = Enumerable
            .Range(1, 32)
            .Select(async index =>
            {
                await start.Task;
                byte[] argument = [(byte)index];
                return index % 2 == 0
                    ? await host.InvokeSegmentsAsync((uint)index, [argument])
                    : await host.InvokeAsync((uint)index, PlumPayload.Pack(argument));
            })
            .ToArray();
        start.SetResult();
        PlumRpcResult<ReadOnlyMemory<byte>>[] results = await Task.WhenAll(calls)
            .WaitAsync(Deadline);
        Assert.That(
            results.Select(result => ((Success<ReadOnlyMemory<byte>>)result.Value).Value.Span[^1]),
            Is.EqualTo(Enumerable.Range(1, 32).Select(index => (byte)index))
        );
        Assert.That(
            pair.Capture!.Requests.Select(bytes =>
                PlumFrame.Decode(bytes, pair.Host.Endpoint.SessionId, 4096).RequestId
            ),
            Is.EqualTo(Enumerable.Range(1, 32).Select(index => (ulong)index))
        );
    }

    [Test]
    public async Task GeneratedFormatterFailureAndBusySendNoRequests()
    {
        await using Pair pair = new(captureRequests: true);
        await pair.Open();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int handlerEntries = 0;
        int reverseEntries = 0;
        await using PlumRpcEndpoint host = new(
            pair.Host,
            (_, _, _) =>
            {
                Interlocked.Increment(ref reverseEntries);
                return ValueTask.FromResult(PlumRpcResult<ReadOnlyMemory<byte>>.Success(default));
            },
            maxCalls: 1
        );
        IAdmissionTestHost? reverse = null;
        await using PlumRpcEndpoint loader = new(pair.Loader, async (_, _, token) =>
        {
            await reverse!.NotifyAsync(token);
            Interlocked.Increment(ref handlerEntries);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return PlumRpcResult<ReadOnlyMemory<byte>>.Success(default);
        });
        reverse = IAdmissionTestClientBindings.Instance.CreateHostProxy(loader);
        IAdmissionTestClient client = IAdmissionTestClientBindings.Instance.CreateClientProxy(host);
        int formatterEntries = 0;
        AdmissionTestRequest probe = new(2)
        {
            BeforeSerialize = () =>
            {
                Interlocked.Increment(ref formatterEntries);
                throw new InvalidOperationException("Probe formatter failed.");
            },
        };
        Task held = client.SendAsync(new(1));
        try
        {
            await entered.Task.WaitAsync(Deadline);
            using CancellationTokenSource canceled = new();
            canceled.Cancel();
            OperationCanceledException? cancellation =
                Assert.CatchAsync<OperationCanceledException>(() =>
                    client.SendAsync(probe, canceled.Token).WaitAsync(Deadline)
                );
            Assert.That(cancellation!.CancellationToken, Is.EqualTo(canceled.Token));
            Assert.That(formatterEntries, Is.Zero);

            Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.SendAsync(probe).WaitAsync(Deadline)
            );
            PlumInvocationException? busy = Assert.ThrowsAsync<PlumInvocationException>(() =>
                client.SendAsync(new(2)).WaitAsync(Deadline)
            );
            Assert.That(busy!.Error.Code, Is.EqualTo(PlumRpcFaultCode.Busy));
            Assert.That(formatterEntries, Is.EqualTo(1));
            Assert.That(handlerEntries, Is.EqualTo(1));
            Assert.That(reverseEntries, Is.EqualTo(1));
            Assert.That(pair.Capture!.Requests, Has.Count.EqualTo(1));
        }
        finally
        {
            release.TrySetResult();
            await held.WaitAsync(Deadline);
        }
        Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.SendAsync(probe).WaitAsync(Deadline)
        );
        Assert.That(formatterEntries, Is.EqualTo(2));
        await client.SendAsync(new(3)).WaitAsync(Deadline);
        Assert.That(handlerEntries, Is.EqualTo(2));
        Assert.That(reverseEntries, Is.EqualTo(2));
        Assert.That(pair.Capture!.Requests, Has.Count.EqualTo(2));

        await pair.Loader.DisposeAsync();
        await host.Completion.WaitAsync(Deadline);
        PlumInvocationException? closed = Assert.ThrowsAsync<PlumInvocationException>(() =>
            client.SendAsync(new(4)).WaitAsync(Deadline)
        );
        Assert.That(closed!.Error.Code, Is.EqualTo(PlumRpcFaultCode.Closed));
    }

    [Test]
    public async Task GeneratedCallsCompetingForFinalSlotSendOnlyOneRequest()
    {
        await using Pair pair = new(captureRequests: true);
        await pair.Open();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int handlerEntries = 0;
        await using PlumRpcEndpoint host = new(pair.Host, Echo, maxCalls: 1);
        await using PlumRpcEndpoint loader = new(pair.Loader, async (_, _, token) =>
        {
            Interlocked.Increment(ref handlerEntries);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return PlumRpcResult<ReadOnlyMemory<byte>>.Success(default);
        });
        IAdmissionTestClient client = IAdmissionTestClientBindings.Instance.CreateClientProxy(host);
        using Barrier bothFormatting = new(2);
        AdmissionTestRequest request = new(1)
        {
            BeforeSerialize = () =>
            {
                if (!bothFormatting.SignalAndWait(Deadline))
                    throw new TimeoutException(
                        "Both calls must enter the formatter before either submits."
                    );
            },
        };
        Task first = Task.Run(() => client.SendAsync(request));
        Task second = Task.Run(() => client.SendAsync(request));
        try
        {
            Task rejected = await Task.WhenAny(first, second).WaitAsync(Deadline);
            PlumInvocationException? busy = Assert.ThrowsAsync<PlumInvocationException>(() =>
                rejected
            );
            Assert.That(busy!.Error.Code, Is.EqualTo(PlumRpcFaultCode.Busy));
            await entered.Task.WaitAsync(Deadline);
            Assert.That(handlerEntries, Is.EqualTo(1));
            Assert.That(pair.Capture!.Requests, Has.Count.EqualTo(1));
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, second)
                .WaitAsync(Deadline)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        Assert.That(first.IsCompletedSuccessfully || second.IsCompletedSuccessfully, Is.True);
        await client.SendAsync(new(2)).WaitAsync(Deadline);
        Assert.That(handlerEntries, Is.EqualTo(2));
    }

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

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancellationStopsLocalWaitAndCancelsRemoteHandler(bool segmented)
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
        Task<PlumRpcResult<ReadOnlyMemory<byte>>> call = (
            segmented
                ? host.InvokeSegmentsAsync(1, [], source.Token)
                : host.InvokeAsync(1, default, source.Token)
        ).AsTask();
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
