using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;

namespace Revolbeat.Plum.Core.Bridge;

/// <summary>
/// Native frame transport and manifest handshake. Does not dispatch business methods or correlate RPC calls.
/// Endpoint thunks must remain in a non-collectible assembly for the process lifetime.
/// </summary>
public sealed class PlumNativePeer : IAsyncDisposable
{
    private static readonly ConcurrentDictionary<nuint, PlumNativePeer> Peers = new();
    private static long s_cookie;
    private static long s_session;
    private readonly Lock _sync = new();
    private readonly Lock _sendSync = new();
    private readonly Lock _disposeSync = new();
    private readonly Channel<PlumFrame> _incoming = Channel.CreateUnbounded<PlumFrame>(
        new UnboundedChannelOptions { SingleReader = true, AllowSynchronousContinuations = false }
    );
    private readonly Channel<PlumFrame> _application = Channel.CreateUnbounded<PlumFrame>(
        new UnboundedChannelOptions { AllowSynchronousContinuations = false }
    );
    private readonly TaskCompletionSource _ready = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly TaskCompletionSource _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly PlumProtocolManifest _manifest;
    private readonly PlumBridgeLimits _offeredLimits;
    private readonly bool _initiator;
    private readonly TimeSpan _handshakeTimeout;
    private readonly TimeSpan _shutdownTimeout;
    private readonly Task _pump;
    private readonly Task? _activation;
    private PlumNativeEndpoint _remote;
    private PlumBridgeLimits _limits;
    private PeerState _state;
    private int _queuedBytes;
    private int _queuedFrames;
    private int _queuedControls;
    private bool _ackQueued;
    private bool _rpcQueues;
    private int _queuedRequests;
    private int _queuedRequestBytes;
    private Task? _disposeTask;

    private enum PeerState
    {
        Negotiating,
        Open,
        Closing,
        Closed,
    }

    public PlumNativeEndpoint Endpoint { get; }
    public Task Ready => _ready.Task;
    public Task Completion => _closed.Task;
    public Exception? Failure
    {
        get
        {
            lock (_sync)
                return field;
        }
        private set;
    }
    public bool IsOpen
    {
        get
        {
            lock (_sync)
                return _state == PeerState.Open && _ready.Task.IsCompletedSuccessfully;
        }
    }
    public PlumBridgeLimits Limits
    {
        get
        {
            lock (_sync)
                return _limits;
        }
    }

    private unsafe PlumNativePeer(
        PlumProtocolManifest manifest,
        PlumBridgeLimits limits,
        bool initiator,
        ulong session,
        PlumNativeEndpoint remote,
        TimeSpan handshakeTimeout,
        TimeSpan shutdownTimeout,
        Task? activation = null
    )
    {
        PlumNativeEndpoint.EnsureSupportedPlatform();
        ArgumentNullException.ThrowIfNull(manifest);
        limits.Validate();
        if (
            handshakeTimeout <= TimeSpan.Zero
            || handshakeTimeout.TotalMilliseconds > int.MaxValue
            || shutdownTimeout <= TimeSpan.Zero
            || shutdownTimeout.TotalMilliseconds > int.MaxValue
        )
            throw new ArgumentOutOfRangeException(
                nameof(handshakeTimeout),
                "Deadlines must be positive and finite."
            );
        if (manifest.Architecture != RuntimeInformation.ProcessArchitecture)
            throw new ArgumentException(
                "The local manifest must describe the current process architecture.",
                nameof(manifest)
            );
        _manifest = manifest;
        _offeredLimits = _limits = limits;
        _initiator = initiator;
        _remote = remote;
        _handshakeTimeout = handshakeTimeout;
        _shutdownTimeout = shutdownTimeout;
        _activation = activation;
        long cookie = Interlocked.Increment(ref s_cookie);
        if (cookie <= 0)
            throw new InvalidOperationException("Endpoint cookie space exhausted.");
        Endpoint = new()
        {
            Size = PlumNativeEndpoint.StructureSize,
            AbiMajor = PlumNativeEndpoint.CurrentAbiMajor,
            SessionId = session,
            Cookie = (nuint)cookie,
            Receive = (nint)(delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)&Receive,
        };
        if (!Peers.TryAdd(Endpoint.Cookie, this))
            throw new InvalidOperationException("Endpoint cookie is already registered.");
        _pump = Task.Run(PumpAsync);
    }

    public static PlumNativePeer CreateHost(
        PlumProtocolManifest manifest,
        PlumBridgeLimits? limits = null,
        TimeSpan? handshakeTimeout = null,
        TimeSpan? shutdownTimeout = null
    )
    {
        long session = Interlocked.Increment(ref s_session);
        if (session <= 0)
            throw new InvalidOperationException("Session ID space exhausted.");
        return new(
            manifest,
            limits ?? new(),
            true,
            (ulong)session,
            default,
            handshakeTimeout ?? TimeSpan.FromSeconds(10),
            shutdownTimeout ?? TimeSpan.FromSeconds(5)
        );
    }

    public static PlumNativePeer Accept(
        PlumNativeEndpoint host,
        PlumProtocolManifest manifest,
        PlumBridgeLimits? limits = null,
        TimeSpan? handshakeTimeout = null,
        TimeSpan? shutdownTimeout = null,
        Task? activation = null
    )
    {
        if (!host.IsValid)
            throw new PlumProtocolException("Invalid host endpoint descriptor.");
        return new(
            manifest,
            limits ?? new(),
            false,
            host.SessionId,
            host,
            handshakeTimeout ?? TimeSpan.FromSeconds(10),
            shutdownTimeout ?? TimeSpan.FromSeconds(5),
            activation
        );
    }

    /// <summary>Attach the endpoint returned by bootstrap and initiate the manifest handshake once.</summary>
    public void Start(PlumNativeEndpoint loader)
    {
        lock (_sendSync)
        {
            lock (_sync)
            {
                if (!_initiator || _state != PeerState.Negotiating || _remote.IsValid)
                    throw new InvalidOperationException(
                        "The host handshake can only be started once."
                    );
                if (!loader.IsValid || loader.SessionId != Endpoint.SessionId)
                    throw new PlumProtocolException("Invalid loader endpoint descriptor.");
                _remote = loader;
            }
            RequireAccepted(
                SendControl(
                    new(
                        PlumFrameKind.Hello,
                        Endpoint.SessionId,
                        Payload: PlumHandshake.Encode(_manifest, _offeredLimits)
                    )
                )
            );
        }
    }

    /// <summary>Send an application frame. Busy on a Request means it was not accepted and may be handled locally.</summary>
    public PlumNativeStatus TrySend(PlumFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.IsControl || frame.SessionId != Endpoint.SessionId)
            throw new ArgumentException(
                "Application frames must belong to this session.",
                nameof(frame)
            );
        return TrySendCore(frame, null);
    }

    // The RPC endpoint writes and validates this request for the current session before sending.
    internal PlumNativeStatus TrySendRequest(byte[] encodedRequest) =>
        TrySendCore(null, encodedRequest);

    private PlumNativeStatus TrySendCore(PlumFrame? frame, byte[]? encodedRequest)
    {
        lock (_sendSync)
        {
            int maxBytes;
            lock (_sync)
            {
                if (_state != PeerState.Open || !_ready.Task.IsCompletedSuccessfully)
                    throw new InvalidOperationException("The connection is not open.");
                maxBytes = _limits.MaxFrameBytes;
            }
            PlumNativeStatus status = InvokeRemote(encodedRequest ?? frame!.Encode(maxBytes));
            if (
                status != PlumNativeStatus.Accepted
                && !(
                    status == PlumNativeStatus.Busy
                    && (frame is null || frame.Kind == PlumFrameKind.Request)
                )
            )
                Finish(new PlumTransportException(status));
            return status;
        }
    }

    public async ValueTask<PlumFrame> ReadAsync(CancellationToken cancellationToken = default)
    {
        PlumFrame frame = await _application
            .Reader.ReadAsync(cancellationToken)
            .ConfigureAwait(false);
        Release(frame);
        return frame;
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
            return new(_disposeTask ??= CloseAsync());
    }

    internal void EnableRpcQueues()
    {
        lock (_sync)
        {
            if (_rpcQueues)
                throw new InvalidOperationException("A native peer can own only one RPC endpoint.");
            if (_limits.MaxQueuedFrames < 2 || _limits.MaxQueuedBytes < 2 * _limits.MaxFrameBytes)
                throw new ArgumentException(
                    "Typed RPC needs at least two queued frames and twice the maximum frame size in queue bytes."
                );
            _rpcQueues = true;
        }
    }

    private async Task CloseAsync()
    {
        lock (_sendSync)
        {
            bool send;
            lock (_sync)
            {
                send = _state is not (PeerState.Closed or PeerState.Closing) && _remote.IsValid;
                if (_state != PeerState.Closed)
                    _state = PeerState.Closing;
            }
            if (send)
            {
                var status = SendControl(new(PlumFrameKind.Close, Endpoint.SessionId));
                if (status != PlumNativeStatus.Accepted)
                    Finish(
                        status == PlumNativeStatus.Closed
                            ? null
                            : new PlumTransportException(status)
                    );
            }
            else if (!_remote.IsValid)
                Finish(null);
        }
        try
        {
            await Completion.WaitAsync(_shutdownTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            var error = new TimeoutException("The Plum peer did not acknowledge shutdown.");
            Finish(error);
            throw error;
        }
        finally
        {
            await _pump.ConfigureAwait(false);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe int Receive(nuint cookie, byte* bytes, uint length)
    {
        // A late callback resolves only a numeric cookie; it never dereferences freed managed state.
        if (!Peers.TryGetValue(cookie, out var peer))
            return (int)PlumNativeStatus.Closed;
        try
        {
            if (bytes is null || length < PlumFrame.HeaderSize || length > 64 * 1024 * 1024)
                throw new PlumProtocolException("Invalid native frame buffer length.");
            return (int)peer.AcceptFrame(new ReadOnlySpan<byte>(bytes, checked((int)length)));
        }
        catch (PlumProtocolException error)
        {
            peer.Finish(error);
            return (int)PlumNativeStatus.InvalidFrame;
        }
        catch (Exception error)
        {
            peer.Finish(error);
            return (int)PlumNativeStatus.InternalFailure;
        }
    }

    private PlumNativeStatus AcceptFrame(ReadOnlySpan<byte> bytes)
    {
        lock (_sync)
        {
            if (_state == PeerState.Closed)
                return PlumNativeStatus.Closed;
            var kind = (PlumFrameKind)bytes[6];
            bool control =
                kind
                is PlumFrameKind.Hello
                    or PlumFrameKind.HelloAck
                    or PlumFrameKind.Close
                    or PlumFrameKind.CloseAck;
            int maximum = control ? PlumFrame.HandshakeMaxBytes : _limits.MaxFrameBytes;
            PlumFrame.ValidateHeader(bytes, Endpoint.SessionId, maximum);
            // The remote peer can send immediately after its HelloAck was accepted, before
            // our pump processes it. Preserve ingress order and defer dispatch until validation.
            if (!control && _state == PeerState.Negotiating && !(_initiator && _ackQueued))
                throw new PlumProtocolException("Application frame received before handshake.");
            if (control && _queuedControls >= 16)
                throw new PlumProtocolException("Control queue capacity exceeded.");
            if (
                _rpcQueues
                && kind == PlumFrameKind.Request
                && (
                    _queuedRequests >= _limits.MaxQueuedFrames / 2
                    || bytes.Length > _limits.MaxQueuedBytes / 2 - _queuedRequestBytes
                )
            )
                return PlumNativeStatus.Busy;
            if (
                !control
                && (
                    _queuedFrames >= _limits.MaxQueuedFrames
                    || bytes.Length > _limits.MaxQueuedBytes - _queuedBytes
                )
            )
                return PlumNativeStatus.Busy;
            // Decode copies the payload. No caller-owned pointer escapes this callback.
            var frame = PlumFrame.Decode(bytes, Endpoint.SessionId, maximum);
            if (control)
                _queuedControls++;
            else
            {
                _queuedFrames++;
                _queuedBytes += bytes.Length;
                if (kind == PlumFrameKind.Request)
                {
                    _queuedRequests++;
                    _queuedRequestBytes += bytes.Length;
                }
            }
            if (!_incoming.Writer.TryWrite(frame))
            {
                Release(frame);
                return PlumNativeStatus.Closed;
            }
            if (_initiator && frame.Kind == PlumFrameKind.HelloAck)
                _ackQueued = true;
            return PlumNativeStatus.Accepted;
        }
    }

    private async Task PumpAsync()
    {
        using var handshakeDeadline = new CancellationTokenSource(_handshakeTimeout);
        bool negotiated = false;
        try
        {
            while (true)
            {
                PlumFrame frame = await _incoming
                    .Reader.ReadAsync(negotiated ? CancellationToken.None : handshakeDeadline.Token)
                    .ConfigureAwait(false);
                if (!frame.IsControl)
                {
                    if (
                        !negotiated
                        || frame.Payload.Length > Limits.MaxFrameBytes - PlumFrame.HeaderSize
                    )
                    {
                        Release(frame);
                        throw new PlumProtocolException(
                            "Application frame violates negotiated limits or handshake ordering."
                        );
                    }
                    if (!_application.Writer.TryWrite(frame))
                        Release(frame);
                    continue;
                }
                Release(frame);
                if (frame.Kind == PlumFrameKind.Close)
                {
                    lock (_sync)
                        if (_state != PeerState.Closed)
                            _state = PeerState.Closing;
                    var status = SendControl(new(PlumFrameKind.CloseAck, Endpoint.SessionId));
                    if (status is not (PlumNativeStatus.Accepted or PlumNativeStatus.Closed))
                        throw new PlumTransportException(status);
                    break;
                }
                if (frame.Kind == PlumFrameKind.CloseAck)
                {
                    lock (_sync)
                        if (_state != PeerState.Closing)
                            throw new PlumProtocolException("Unsolicited CloseAck.");
                    break;
                }
                lock (_sync)
                    if (_state != PeerState.Negotiating || negotiated || !_remote.IsValid)
                        throw new PlumProtocolException("Unexpected handshake frame.");
                var (remoteManifest, remoteLimits) = PlumHandshake.Decode(frame.Payload.Span);
                if (!_initiator && frame.Kind == PlumFrameKind.Hello)
                {
                    if (_activation is not null)
                        await _activation.WaitAsync(handshakeDeadline.Token).ConfigureAwait(false);
                    try
                    {
                        _manifest.EnsureCompatible(remoteManifest);
                    }
                    catch (PlumProtocolMismatchException)
                    {
                        RequireAccepted(
                            SendControl(
                                new(
                                    PlumFrameKind.HelloAck,
                                    Endpoint.SessionId,
                                    Status: 1,
                                    Payload: PlumHandshake.Encode(_manifest, _offeredLimits)
                                )
                            )
                        );
                        throw;
                    }
                    Open(_offeredLimits.Negotiate(remoteLimits));
                    RequireAccepted(
                        SendControl(
                            new(
                                PlumFrameKind.HelloAck,
                                Endpoint.SessionId,
                                Payload: PlumHandshake.Encode(_manifest, Limits)
                            )
                        )
                    );
                }
                else if (_initiator && frame.Kind == PlumFrameKind.HelloAck)
                {
                    _manifest.EnsureCompatible(remoteManifest);
                    if (frame.Status != 0)
                        throw new PlumProtocolMismatchException(
                            "The remote endpoint rejected the protocol manifest."
                        );
                    if (_offeredLimits.Negotiate(remoteLimits) != remoteLimits)
                        throw new PlumProtocolException(
                            "HelloAck attempted to increase the offered limits."
                        );
                    Open(remoteLimits);
                }
                else
                    throw new PlumProtocolException("Handshake direction is invalid.");
                negotiated = true;
                _ready.TrySetResult();
            }
        }
        catch (OperationCanceledException)
        {
            Finish(new TimeoutException("Plum protocol handshake timed out."));
        }
        catch (ChannelClosedException)
        { /* The native callback or disposal already recorded the reason. */
        }
        catch (Exception error)
        {
            Abort(error);
        }
        finally
        {
            Finish(null);
            while (_incoming.Reader.TryRead(out var frame))
                Release(frame);
            while (_application.Reader.TryRead(out var frame))
                Release(frame);
        }
    }

    private void Open(PlumBridgeLimits limits)
    {
        lock (_sync)
        {
            if (_state != PeerState.Negotiating)
                throw new PlumProtocolException("Connection closed during handshake.");
            _limits = limits;
            _state = PeerState.Open;
        }
    }

    private void Release(PlumFrame frame)
    {
        lock (_sync)
        {
            if (frame.IsControl)
                _queuedControls--;
            else
            {
                _queuedFrames--;
                _queuedBytes -= PlumFrame.HeaderSize + frame.Payload.Length;
                if (frame.Kind == PlumFrameKind.Request)
                {
                    _queuedRequests--;
                    _queuedRequestBytes -= PlumFrame.HeaderSize + frame.Payload.Length;
                }
            }
        }
    }

    private PlumNativeStatus SendControl(PlumFrame frame)
    {
        lock (_sendSync)
            return InvokeRemote(frame.Encode(PlumFrame.HandshakeMaxBytes));
    }

    private unsafe PlumNativeStatus InvokeRemote(byte[] bytes)
    {
        if (!_remote.IsValid)
            return PlumNativeStatus.Closed;
        fixed (byte* pointer = bytes)
            return (PlumNativeStatus)
                ((delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)_remote.Receive)(
                    _remote.Cookie,
                    pointer,
                    (uint)bytes.Length
                );
    }

    private void RequireAccepted(PlumNativeStatus status)
    {
        if (status != PlumNativeStatus.Accepted)
        {
            var error = new PlumTransportException(status);
            Finish(error);
            throw error;
        }
    }

    internal void Abort(Exception error)
    {
        lock (_sendSync)
        {
            try
            {
                SendControl(new(PlumFrameKind.Close, Endpoint.SessionId));
            }
            finally
            {
                Finish(error);
            }
        }
    }

    private void Finish(Exception? error)
    {
        lock (_sync)
        {
            if (_state == PeerState.Closed)
                return;
            _state = PeerState.Closed;
            Failure = error;
            Peers.TryRemove(Endpoint.Cookie, out _);
            _incoming.Writer.TryComplete();
            _application.Writer.TryComplete(error);
            _ready.TrySetException(error ?? new ObjectDisposedException(nameof(PlumNativePeer)));
            _closed.TrySetResult();
        }
    }
}
