namespace Revolbeat.Plum.Core.Bridge;

/// <summary>Transport storage limits; these do not bound allocations inside application deserializers.</summary>
public sealed record PlumBridgeLimits
{
    public int MaxFrameBytes { get; init; } = 4 * 1024 * 1024;
    public int MaxQueuedBytes { get; init; } = 16 * 1024 * 1024;
    public int MaxQueuedFrames { get; init; } = 128;

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxFrameBytes, 256);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxFrameBytes, 64 * 1024 * 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxQueuedBytes, MaxFrameBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxQueuedFrames, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxQueuedFrames, 65536);
    }

    public PlumBridgeLimits Negotiate(PlumBridgeLimits other)
    {
        Validate();
        other.Validate();
        return new()
        {
            MaxFrameBytes = Math.Min(MaxFrameBytes, other.MaxFrameBytes),
            MaxQueuedBytes = Math.Min(MaxQueuedBytes, other.MaxQueuedBytes),
            MaxQueuedFrames = Math.Min(MaxQueuedFrames, other.MaxQueuedFrames),
        };
    }
}
