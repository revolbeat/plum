using Polyester;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Hosting.Errors;

namespace Revolbeat.Plum.Hosting;

/// <summary>Loader location and transport policy. The bootstrap name is fixed by Plum.</summary>
public sealed record PlumLoaderOptions
{
    public required string AssemblyPath { get; init; }
    public required string RuntimeConfigPath { get; init; }
    public PlumBridgeLimits Limits { get; init; } = new();
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    internal PlumResult<Unit> Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(AssemblyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(RuntimeConfigPath);
        if (
            !Path.IsPathFullyQualified(AssemblyPath)
            || !Path.IsPathFullyQualified(RuntimeConfigPath)
        )
            throw new ArgumentException(
                "Loader assembly and runtime configuration paths must be absolute."
            );
        ArgumentNullException.ThrowIfNull(Limits);
        Limits.Validate();
        if (
            HandshakeTimeout <= TimeSpan.Zero
            || HandshakeTimeout.TotalMilliseconds > int.MaxValue
            || ShutdownTimeout <= TimeSpan.Zero
            || ShutdownTimeout.TotalMilliseconds > int.MaxValue
        )
            throw new ArgumentOutOfRangeException(
                nameof(HandshakeTimeout),
                "Deadlines must be positive and finite."
            );
        if (!File.Exists(AssemblyPath))
            return PlumResult<Unit>.Failure(new LoaderFailure(AssemblyPath, "find assembly"));
        if (!File.Exists(RuntimeConfigPath))
            return PlumResult<Unit>.Failure(
                new LoaderFailure(RuntimeConfigPath, "find runtime configuration")
            );
        return PlumResult<Unit>.Success(Unit.Instance);
    }
}
