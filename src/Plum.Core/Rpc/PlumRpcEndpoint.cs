using System.Text;
using Polyester;
using Revolbeat.Plum.Core.Bridge;

namespace Revolbeat.Plum.Core.Rpc;

/// <summary>Bounded duplex call correlation above a negotiated native frame peer.</summary>
public sealed class PlumRpcEndpoint : IAsyncDisposable
{
    private readonly Lock _submit = new();
    private readonly Lock _handlersSync = new();
    private readonly Dictionary<ulong, Pending> _outgoing = [];
    private readonly Dictionary<ulong, Incoming> _incoming = [];
    private readonly PlumDispatch _dispatch;
    private readonly int _maxCalls;
    private ulong _nextRequest;
    private ulong _lastIncoming;
    private bool _closed;
    private Exception? _cancellationFailure;

    private sealed class Pending(PlumRpcEndpoint owner, ulong id, CancellationToken token)
    {
        public PlumRpcEndpoint Owner { get; } = owner;
        public ulong Id { get; } = id;
        public CancellationToken Token { get; } = token;
        public bool Sent { get; set; }
        public TaskCompletionSource<PlumRpcResult<ReadOnlyMemory<byte>>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Incoming : IDisposable
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public Task CancellationTask { get; set; } = Task.CompletedTask;
        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Lock Sync { get; } = new();
        public bool Finished { get; set; }
        public bool CancellationRequested { get; set; }

        public void Dispose() => Cancellation.Dispose();
    }

    public PlumNativePeer Peer { get; }
    public Task Completion { get; }
    public Exception? CancellationFailure => Volatile.Read(ref _cancellationFailure);

    public PlumRpcEndpoint(PlumNativePeer peer, PlumDispatch dispatch, int maxCalls = 128)
    {
        ArgumentNullException.ThrowIfNull(peer);
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCalls, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxCalls, 65536);
        Peer = peer;
        _dispatch = dispatch;
        _maxCalls = maxCalls;
        peer.EnableRpcQueues();
        Completion = Task.Run(PumpAsync);
    }

    public ValueTask<PlumRpcResult<ReadOnlyMemory<byte>>> InvokeAsync(
        uint operationId,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default
    ) => InvokeCoreAsync(operationId, payload, null, cancellationToken);

    /// <summary>Invoke with serialized arguments in declaration order.</summary>
    /// <remarks>Keep the segment arrays unchanged during submission, until this method returns.</remarks>
    public ValueTask<PlumRpcResult<ReadOnlyMemory<byte>>> InvokeSegmentsAsync(
        uint operationId,
        byte[][] segments,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(segments);
        return InvokeCoreAsync(operationId, default, segments, cancellationToken);
    }

    private async ValueTask<PlumRpcResult<ReadOnlyMemory<byte>>> InvokeCoreAsync(
        uint operationId,
        ReadOnlyMemory<byte> payload,
        byte[][]? segments,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(operationId);
        cancellationToken.ThrowIfCancellationRequested();
        long payloadLength = segments is null
            ? payload.Length
            : PlumPayload.GetPackedLength(segments);
        Pending pending;
        CancellationTokenRegistration registration;
        lock (_submit)
        {
            if (_closed || !Peer.IsOpen)
                return Failed(PlumRpcFaultCode.Closed, "The connection is closed.");
            int maxBytes = Peer.Limits.MaxFrameBytes;
            if (payloadLength > maxBytes - PlumFrame.HeaderSize)
                return Failed(
                    PlumRpcFaultCode.SerializationFailure,
                    "The serialized request exceeds the frame limit."
                );
            if (_outgoing.Count >= _maxCalls)
                return Failed(PlumRpcFaultCode.Busy, "Outgoing call capacity is exhausted.");
            if (_nextRequest == ulong.MaxValue)
                throw new InvalidOperationException("Plum request ID space exhausted.");
            pending = new(this, ++_nextRequest, cancellationToken);
            _outgoing.Add(pending.Id, pending);
            registration = cancellationToken.UnsafeRegister(
                static state =>
                {
                    Pending call = (Pending)state!;
                    if (call.Completion.TrySetCanceled(call.Token))
                        _ = Task.Run(() => call.Owner.SendCancellation(call));
                },
                pending
            );
            if (cancellationToken.IsCancellationRequested)
            {
                _outgoing.Remove(pending.Id);
                pending.Completion.TrySetCanceled(cancellationToken);
            }
            else
            {
                try
                {
                    PlumNativeStatus status;
                    if (segments is null)
                    {
                        status = Peer.TrySend(
                            new(
                                PlumFrameKind.Request,
                                Peer.Endpoint.SessionId,
                                pending.Id,
                                operationId,
                                Payload: payload
                            )
                        );
                    }
                    else
                    {
                        byte[] request = PlumFrame.AllocateEncoded(
                            PlumFrameKind.Request,
                            Peer.Endpoint.SessionId,
                            pending.Id,
                            operationId,
                            status: 0,
                            (int)payloadLength,
                            maxBytes
                        );
                        PlumPayload.WriteSegments(segments, request.AsSpan(PlumFrame.HeaderSize));
                        status = Peer.TrySendRequest(request);
                    }
                    pending.Sent = status == PlumNativeStatus.Accepted;
                    if (!pending.Sent)
                    {
                        _outgoing.Remove(pending.Id);
                        pending.Completion.TrySetResult(
                            Failed(
                                status == PlumNativeStatus.Busy
                                    ? PlumRpcFaultCode.Busy
                                    : PlumRpcFaultCode.Closed,
                                $"Request admission returned {status}."
                            )
                        );
                    }
                }
                catch
                {
                    _outgoing.Remove(pending.Id);
                    registration.Unregister();
                    throw;
                }
            }
        }
        segments = null;
        payload = default;
        try
        {
            return await pending.Completion.Task.ConfigureAwait(false);
        }
        finally
        {
            registration.Dispose();
        }
    }

    private void SendCancellation(Pending pending)
    {
        lock (_submit)
        {
            if (_closed || !pending.Sent || !_outgoing.ContainsKey(pending.Id))
                return;
            SendTerminal(new(PlumFrameKind.Cancel, Peer.Endpoint.SessionId, pending.Id));
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            await Peer.Ready.ConfigureAwait(false);
            while (true)
            {
                PlumFrame frame = await Peer.ReadAsync().ConfigureAwait(false);
                switch (frame.Kind)
                {
                    case PlumFrameKind.Request:
                        Admit(frame);
                        break;
                    case PlumFrameKind.Cancel:
                        CancelIncoming(frame.RequestId);
                        break;
                    case PlumFrameKind.Response:
                    case PlumFrameKind.Fault:
                    case PlumFrameKind.Canceled:
                        CompleteOutgoing(frame);
                        break;
                    default:
                        throw new PlumProtocolException("Unexpected RPC frame.");
                }
            }
        }
        catch (Exception error)
        {
            if (Peer.IsOpen)
                Peer.Abort(error);
        }
        finally
        {
            lock (_submit)
            {
                _closed = true;
                foreach (Pending pending in _outgoing.Values)
                    pending.Completion.TrySetResult(
                        Failed(PlumRpcFaultCode.Closed, "The connection was closed.")
                    );
                _outgoing.Clear();
            }
            ulong[] ids;
            lock (_handlersSync)
                ids = _incoming.Keys.ToArray();
            foreach (ulong id in ids)
                CancelIncoming(id);
        }
    }

    private void Admit(PlumFrame frame)
    {
        Incoming? incoming = null;
        lock (_handlersSync)
        {
            if (frame.RequestId <= _lastIncoming)
                throw new PlumProtocolException("Incoming request IDs must increase.");
            _lastIncoming = frame.RequestId;
            if (_incoming.Count < _maxCalls)
            {
                incoming = new();
                _incoming.Add(frame.RequestId, incoming);
            }
        }
        if (incoming is null)
        {
            SendFault(
                frame.RequestId,
                new(PlumRpcFaultCode.Busy, "Incoming call capacity is exhausted.")
            );
            return;
        }
        Incoming invocation = incoming;
        _ = Task.Run(() => DispatchAsync(frame, invocation));
    }

    private async Task DispatchAsync(PlumFrame frame, Incoming incoming)
    {
        try
        {
            bool canceledBeforeDispatch;
            lock (incoming.Sync)
                canceledBeforeDispatch = incoming.CancellationRequested;
            if (canceledBeforeDispatch)
            {
                SendTerminal(new(PlumFrameKind.Canceled, Peer.Endpoint.SessionId, frame.RequestId));
                return;
            }
            incoming.Cancellation.Token.ThrowIfCancellationRequested();
            PlumRpcResult<ReadOnlyMemory<byte>> result = await _dispatch(
                    frame.OperationId,
                    frame.Payload,
                    incoming.Cancellation.Token
                )
                .ConfigureAwait(false);
            switch (result.Value)
            {
                case Success<ReadOnlyMemory<byte>>(ReadOnlyMemory<byte> payload):
                    if (payload.Length > Peer.Limits.MaxFrameBytes - PlumFrame.HeaderSize)
                        SendFault(
                            frame.RequestId,
                            new(
                                PlumRpcFaultCode.SerializationFailure,
                                "The serialized result exceeds the frame limit."
                            )
                        );
                    else
                        SendTerminal(
                            new(
                                PlumFrameKind.Response,
                                Peer.Endpoint.SessionId,
                                frame.RequestId,
                                Payload: payload
                            )
                        );
                    break;
                case Failure<PlumRpcError>(PlumRpcError error):
                    SendFault(frame.RequestId, error);
                    break;
                default:
                    SendFault(
                        frame.RequestId,
                        new(
                            PlumRpcFaultCode.RemoteFailure,
                            "The handler returned an uninitialized result."
                        )
                    );
                    break;
            }
        }
        catch (OperationCanceledException) when (incoming.Cancellation.IsCancellationRequested)
        {
            SendTerminal(new(PlumFrameKind.Canceled, Peer.Endpoint.SessionId, frame.RequestId));
        }
        catch (Exception)
        {
            SendFault(
                frame.RequestId,
                new(PlumRpcFaultCode.RemoteFailure, "The remote handler failed.")
            );
        }
        finally
        {
            Task cancellation;
            lock (incoming.Sync)
            {
                incoming.Finished = true;
                cancellation = incoming.CancellationTask;
            }
            try
            {
                await cancellation.ConfigureAwait(false);
            }
            catch (AggregateException) { }
            incoming.Dispose();
            lock (_handlersSync)
                _incoming.Remove(frame.RequestId);
            incoming.Completion.TrySetResult();
        }
    }

    private void CancelIncoming(ulong id)
    {
        Incoming? incoming;
        lock (_handlersSync)
            _incoming.TryGetValue(id, out incoming);
        if (incoming is null)
            return; // A completed request may race its Cancel.
        lock (incoming.Sync)
        {
            if (incoming.Finished || incoming.CancellationRequested)
                return;
            incoming.CancellationRequested = true;
            incoming.CancellationTask = Task.Run(async () =>
            {
                try
                {
                    await incoming.Cancellation.CancelAsync().ConfigureAwait(false);
                }
                catch (AggregateException error)
                {
                    Volatile.Write(ref _cancellationFailure, error);
                }
            });
        }
    }

    private void CompleteOutgoing(PlumFrame frame)
    {
        lock (_submit)
        {
            if (!_outgoing.TryGetValue(frame.RequestId, out Pending? pending))
                throw new PlumProtocolException("Unsolicited or duplicate RPC completion.");
            if (frame.Kind == PlumFrameKind.Response)
                pending.Completion.TrySetResult(
                    PlumRpcResult<ReadOnlyMemory<byte>>.Success(frame.Payload)
                );
            else if (frame.Kind == PlumFrameKind.Canceled)
                pending.Completion.TrySetCanceled(new CancellationToken(canceled: true));
            else
            {
                if (frame.Payload.Length > 8192 || !Enum.IsDefined((PlumRpcFaultCode)frame.Status))
                    throw new PlumProtocolException("Invalid RPC fault payload.");
                string detail = new UTF8Encoding(false, true).GetString(frame.Payload.Span);
                pending.Completion.TrySetResult(Failed((PlumRpcFaultCode)frame.Status, detail));
            }
            _outgoing.Remove(frame.RequestId);
        }
    }

    private void SendFault(ulong id, PlumRpcError error)
    {
        byte[] text = Encoding.UTF8.GetBytes(error.Detail);
        if (text.Length > Math.Min(8192, Peer.Limits.MaxFrameBytes - PlumFrame.HeaderSize))
            text = "Remote diagnostic exceeded the limit."u8.ToArray();
        SendTerminal(
            new(
                PlumFrameKind.Fault,
                Peer.Endpoint.SessionId,
                id,
                Status: (int)error.Code,
                Payload: text
            )
        );
    }

    private void SendTerminal(PlumFrame frame)
    {
        try
        {
            if (Peer.IsOpen && Peer.TrySend(frame) != PlumNativeStatus.Accepted)
                Peer.Abort(
                    new PlumProtocolException(
                        "A required RPC completion/control frame was rejected."
                    )
                );
        }
        catch (Exception error)
        {
            Peer.Abort(error);
        }
    }

    private static PlumRpcResult<ReadOnlyMemory<byte>> Failed(
        PlumRpcFaultCode code,
        string detail
    ) => PlumRpcResult<ReadOnlyMemory<byte>>.Failure(new(code, detail));

    public async ValueTask DisposeAsync()
    {
        await Peer.DisposeAsync().ConfigureAwait(false);
        await WaitForHandlersAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    public async Task WaitForHandlersAsync()
    {
        await Completion.ConfigureAwait(false);
        Task[] handlers;
        lock (_handlersSync)
            handlers = _incoming.Values.Select(call => call.Completion.Task).ToArray();
        await Task.WhenAll(handlers).ConfigureAwait(false);
    }
}
