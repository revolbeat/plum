namespace Revolbeat.Plum.Core.Bridge;

public class PlumProtocolException(string message) : Exception(message);

public sealed class PlumProtocolMismatchException(string message) : PlumProtocolException(message);

public sealed class PlumTransportException(PlumNativeStatus status)
    : PlumProtocolException($"The remote endpoint rejected the frame: {status}.")
{
    public PlumNativeStatus Status { get; } = status;
}
