using Failure.CompilerServices;
using Polyester;
using Polyester.CompilerServices;

namespace Revolbeat.Plum.Core.Rpc;

public enum PlumRpcFaultCode
{
    UnknownOperation = 1,
    InvalidPayload = 2,
    Busy = 3,
    RemoteFailure = 4,
    SerializationFailure = 5,
    Closed = 6,
}

[Failure("Plum call failed ({Code}): {Detail}")]
[FailureImpl]
public readonly partial record struct PlumRpcError(PlumRpcFaultCode Code, string Detail);

[ResultImpl]
public readonly partial union PlumRpcResult<T>(Success<T>, Failure<PlumRpcError>);

/// <summary>Adapter for a faulted Task signature; ordinary business failures remain serialized result values.</summary>
public sealed class PlumInvocationException(PlumRpcError error) : Exception(error.ToString())
{
    public PlumRpcError Error { get; } = error;
}

public delegate ValueTask<PlumRpcResult<ReadOnlyMemory<byte>>> PlumDispatch(
    uint operationId,
    ReadOnlyMemory<byte> payload,
    CancellationToken cancellationToken
);
