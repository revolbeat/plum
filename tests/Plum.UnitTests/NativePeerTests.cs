using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Revolbeat.Plum.Core.Bridge;

namespace Plum.UnitTests;

[TestFixture]
public class NativePeerTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    internal static unsafe PlumNativeStatus Receive(PlumNativeEndpoint endpoint, byte[] bytes)
    {
        fixed (byte* pointer = bytes)
            return (PlumNativeStatus)
                ((delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)endpoint.Receive)(
                    endpoint.Cookie,
                    pointer,
                    (uint)bytes.Length
                );
    }

    private static async Task Connect(PlumNativePeer host, PlumNativePeer client)
    {
        host.Start(client.Endpoint);
        await Task.WhenAll(host.Ready, client.Ready).WaitAsync(Deadline);
    }

    [Test]
    public async Task HandshakeNegotiatesLimitsAndCopiesDuplexFrames()
    {
        await using var host = PlumNativePeer.CreateHost(
            Manifests.Create(),
            new() { MaxFrameBytes = 1024, MaxQueuedBytes = 2048 }
        );
        await using var client = PlumNativePeer.Accept(
            host.Endpoint,
            Manifests.Create(),
            new()
            {
                MaxFrameBytes = 512,
                MaxQueuedBytes = 4096,
                MaxQueuedFrames = 7,
            }
        );
        await Connect(host, client);
        Assert.That(host.Limits, Is.EqualTo(client.Limits));
        Assert.That(
            host.Limits,
            Is.EqualTo(
                new PlumBridgeLimits
                {
                    MaxFrameBytes = 512,
                    MaxQueuedBytes = 2048,
                    MaxQueuedFrames = 7,
                }
            )
        );
        var request = new PlumFrame(
            PlumFrameKind.Request,
            host.Endpoint.SessionId,
            1,
            9,
            Payload: new byte[] { 1, 2, 3 }
        );
        byte[] bytes = request.Encode(512);
        Assert.That(Receive(client.Endpoint, bytes), Is.EqualTo(PlumNativeStatus.Accepted));
        bytes[40] = 255;
        var received = await client.ReadAsync().AsTask().WaitAsync(Deadline);
        Assert.That(received.Payload.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(
            client.TrySend(
                new(PlumFrameKind.Response, host.Endpoint.SessionId, 1, Payload: received.Payload)
            ),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        var response = await host.ReadAsync().AsTask().WaitAsync(Deadline);
        Assert.That(response.Kind, Is.EqualTo(PlumFrameKind.Response));
        Assert.That(response.RequestId, Is.EqualTo(1));
        Assert.That(response.Payload.ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
    }

    [Test]
    public async Task ManifestMismatchNeverOpensEitherPeer()
    {
        await using var host = PlumNativePeer.CreateHost(Manifests.Create());
        await using var client = PlumNativePeer.Accept(
            host.Endpoint,
            Manifests.Create(clientVersion: 2)
        );
        host.Start(client.Endpoint);
        Assert.ThrowsAsync<PlumProtocolMismatchException>(async () =>
            await host.Ready.WaitAsync(Deadline)
        );
        Assert.ThrowsAsync<PlumProtocolMismatchException>(async () =>
            await client.Ready.WaitAsync(Deadline)
        );
        Assert.That(host.IsOpen, Is.False);
        Assert.That(client.IsOpen, Is.False);
        Assert.Throws<InvalidOperationException>(() =>
            host.TrySend(new(PlumFrameKind.Request, host.Endpoint.SessionId, 1, 1))
        );
    }

    [Test]
    public async Task ApplicationFrameImmediatelyAfterHelloAckWaitsForValidation()
    {
        var host = PlumNativePeer.CreateHost(Manifests.Create());
        host.Start(SilentEndpoint(host.Endpoint.SessionId));
        var ack = new PlumFrame(
            PlumFrameKind.HelloAck,
            host.Endpoint.SessionId,
            Payload: PlumHandshake.Encode(Manifests.Create(), new())
        );
        Assert.That(
            Receive(host.Endpoint, ack.Encode(PlumFrame.HandshakeMaxBytes)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        var request = new PlumFrame(PlumFrameKind.Request, host.Endpoint.SessionId, 1, 1);
        Assert.That(
            Receive(host.Endpoint, request.Encode(256)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        await host.Ready.WaitAsync(Deadline);
        Assert.That((await host.ReadAsync().AsTask().WaitAsync(Deadline)).RequestId, Is.EqualTo(1));
        var closing = host.DisposeAsync().AsTask();
        Assert.That(
            Receive(
                host.Endpoint,
                new PlumFrame(PlumFrameKind.CloseAck, host.Endpoint.SessionId).Encode(256)
            ),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        await closing.WaitAsync(Deadline);
        Assert.That(host.Failure, Is.Null);
    }

    [TestCase("Frames")]
    [TestCase("Bytes")]
    public async Task SaturationRejectsWithoutDroppingAcceptedFrames(string bound)
    {
        var limits = new PlumBridgeLimits
        {
            MaxFrameBytes = 256,
            MaxQueuedBytes = bound == "Bytes" ? 256 : 1024,
            MaxQueuedFrames = bound == "Frames" ? 1 : 10,
        };
        await using var host = PlumNativePeer.CreateHost(Manifests.Create(), limits);
        await using var client = PlumNativePeer.Accept(host.Endpoint, Manifests.Create(), limits);
        await Connect(host, client);
        var first = new PlumFrame(
            PlumFrameKind.Request,
            host.Endpoint.SessionId,
            1,
            1,
            Payload: new byte[180]
        );
        Assert.That(host.TrySend(first), Is.EqualTo(PlumNativeStatus.Accepted));
        Assert.That(host.TrySend(first with { RequestId = 2 }), Is.EqualTo(PlumNativeStatus.Busy));
        Assert.That(host.IsOpen, Is.True);
        Assert.That(
            (await client.ReadAsync().AsTask().WaitAsync(Deadline)).RequestId,
            Is.EqualTo(1)
        );
        Assert.That(
            host.TrySend(first with { RequestId = 3 }),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        Assert.That(
            (await client.ReadAsync().AsTask().WaitAsync(Deadline)).RequestId,
            Is.EqualTo(3)
        );
    }

    [Test]
    public async Task CloseWorksWithFullQueueAndRejectsLateCallbacks()
    {
        var limits = new PlumBridgeLimits { MaxQueuedFrames = 1 };
        await using var host = PlumNativePeer.CreateHost(Manifests.Create(), limits);
        await using var client = PlumNativePeer.Accept(host.Endpoint, Manifests.Create(), limits);
        await Connect(host, client);
        Assert.That(
            host.TrySend(new(PlumFrameKind.Request, host.Endpoint.SessionId, 1, 1)),
            Is.EqualTo(PlumNativeStatus.Accepted)
        );
        var stale = client.Endpoint;
        await host.DisposeAsync().AsTask().WaitAsync(Deadline);
        await client.Completion.WaitAsync(Deadline);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.That(Receive(stale, []), Is.EqualTo(PlumNativeStatus.Closed));
        Assert.That(host.Failure, Is.Null);
        Assert.That(client.Failure, Is.Null);
    }

    [Test]
    public async Task SimultaneousCloseIsIdempotent()
    {
        await using var host = PlumNativePeer.CreateHost(Manifests.Create());
        await using var client = PlumNativePeer.Accept(host.Endpoint, Manifests.Create());
        await Connect(host, client);
        await Task.WhenAll(host.DisposeAsync().AsTask(), client.DisposeAsync().AsTask())
            .WaitAsync(Deadline);
        Assert.That(host.IsOpen || client.IsOpen, Is.False);
        Assert.That(host.Failure, Is.Null);
        Assert.That(client.Failure, Is.Null);
    }

    [Test]
    public async Task MalformedNativeFrameClosesReceiver()
    {
        await using var host = PlumNativePeer.CreateHost(Manifests.Create());
        byte[] bytes = new PlumFrame(PlumFrameKind.Hello, host.Endpoint.SessionId).Encode(256);
        bytes[0] = 0;
        Assert.That(Receive(host.Endpoint, bytes), Is.EqualTo(PlumNativeStatus.InvalidFrame));
        await host.Completion.WaitAsync(Deadline);
        Assert.That(host.Failure, Is.TypeOf<PlumProtocolException>());
        Assert.ThrowsAsync<PlumProtocolException>(async () => await host.Ready);
    }

    [Test]
    public async Task ApplicationFrameBeforeHandshakeIsRejected()
    {
        await using var host = PlumNativePeer.CreateHost(Manifests.Create());
        var frame = new PlumFrame(PlumFrameKind.Request, host.Endpoint.SessionId, 1, 1);
        Assert.Throws<InvalidOperationException>(() => host.TrySend(frame));
        Assert.That(
            Receive(host.Endpoint, frame.Encode(256)),
            Is.EqualTo(PlumNativeStatus.InvalidFrame)
        );
        Assert.ThrowsAsync<PlumProtocolException>(async () => await host.Ready.WaitAsync(Deadline));
    }

    [Test]
    public async Task HandshakeTimeoutRemovesEndpoint()
    {
        await using var host = PlumNativePeer.CreateHost(
            Manifests.Create(),
            handshakeTimeout: TimeSpan.FromMilliseconds(30)
        );
        Assert.ThrowsAsync<TimeoutException>(async () => await host.Ready.WaitAsync(Deadline));
        Assert.That(Receive(host.Endpoint, []), Is.EqualTo(PlumNativeStatus.Closed));
    }

    [Test]
    public async Task ShutdownTimeoutRemovesUnresponsiveEndpoint()
    {
        var host = PlumNativePeer.CreateHost(
            Manifests.Create(),
            shutdownTimeout: TimeSpan.FromMilliseconds(30)
        );
        host.Start(SilentEndpoint(host.Endpoint.SessionId));
        Assert.ThrowsAsync<TimeoutException>(async () => await host.DisposeAsync());
        Assert.That(
            host.Failure?.Message,
            Is.EqualTo("The Plum peer did not acknowledge shutdown.")
        );
        Assert.That(Receive(host.Endpoint, []), Is.EqualTo(PlumNativeStatus.Closed));
        Assert.ThrowsAsync<TimeoutException>(async () => await host.Ready);
    }

    private static unsafe PlumNativeEndpoint SilentEndpoint(ulong session) =>
        new()
        {
            Size = 32,
            AbiMajor = 1,
            SessionId = session,
            Cookie = 1,
            Receive = (nint)
                (delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)&AcceptWithoutReply,
        };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe int AcceptWithoutReply(nuint cookie, byte* bytes, uint length) => 0;
}
