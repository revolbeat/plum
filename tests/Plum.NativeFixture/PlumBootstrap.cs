using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Plum.NativeSmoke;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.PluginLoader;

namespace Plum.NativeFixture;

// Handwritten native fixture, matching the future generator's fixed entry point.
public static class PlumBootstrap
{
    private static readonly ConcurrentDictionary<nuint, Task> Sessions = new();

    public static int Connect(nint host, nint loader)
    {
        try
        {
            int status = PlumLoaderBootstrap.Connect(
                host,
                loader,
                SmokeProtocol.Manifest,
                out var peer,
                new()
                {
                    MaxFrameBytes = 1024 * 1024,
                    MaxQueuedBytes = 4 * 1024 * 1024,
                    MaxQueuedFrames = 32,
                }
            );
            if (peer is not null)
            {
                var task = Task.Run(() => ServeAsync(peer));
                Sessions[peer.Endpoint.Cookie] = task;
                _ = task.ContinueWith(
                    completed => Sessions.TryRemove(peer.Endpoint.Cookie, out _),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
            }
            return status;
        }
        catch (Exception)
        {
            return (int)PlumNativeStatus.InternalFailure;
        }
    }

    private static async Task ServeAsync(PlumNativePeer peer)
    {
        try
        {
            await peer.Ready.ConfigureAwait(false);
            Send(
                peer,
                new(
                    PlumFrameKind.Request,
                    peer.Endpoint.SessionId,
                    1,
                    2,
                    Payload: "loader-ready"u8.ToArray()
                )
            );
            while (true)
            {
                var frame = await peer.ReadAsync().ConfigureAwait(false);
                if (frame.Kind == PlumFrameKind.Response && frame.RequestId == 1)
                {
                    if (!frame.Payload.Span.SequenceEqual("host-ack"u8))
                        throw new InvalidOperationException("Incorrect host callback response.");
                    Send(
                        peer,
                        new(
                            PlumFrameKind.Request,
                            peer.Endpoint.SessionId,
                            2,
                            2,
                            Payload: "callback-confirmed"u8.ToArray()
                        )
                    );
                }
                else if (frame.Kind == PlumFrameKind.Request && frame.OperationId == 1)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Send(
                        peer,
                        new(
                            PlumFrameKind.Response,
                            peer.Endpoint.SessionId,
                            frame.RequestId,
                            Payload: frame.Payload
                        )
                    );
                }
                else if (frame.Kind == PlumFrameKind.Request && frame.OperationId == 3)
                {
                    Send(
                        peer,
                        new(
                            PlumFrameKind.Response,
                            peer.Endpoint.SessionId,
                            frame.RequestId,
                            Payload: Encoding.UTF8.GetBytes(
                                RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "unexpected-AOT"
                            )
                        )
                    );
                }
                else
                    throw new InvalidOperationException("Unexpected smoke frame.");
            }
        }
        catch (PlumProtocolMismatchException)
        { /* Expected mismatch smoke case; no business work ran. */
        }
        catch (ChannelClosedException) when (peer.Failure is null) { }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Managed fixture failed: {error}");
        }
        finally
        {
            try
            {
                await peer.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Managed fixture cleanup failed: {error}");
            }
        }
    }

    private static void Send(PlumNativePeer peer, PlumFrame frame)
    {
        var status = peer.TrySend(frame);
        if (status != PlumNativeStatus.Accepted)
            throw new PlumTransportException(status);
    }
}
