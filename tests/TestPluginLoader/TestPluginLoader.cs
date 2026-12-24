using System.Collections.Concurrent;
using TestPluginLoader.Contract;
using TestPluginLoader.Contract.Models;

namespace TestPluginLoader;

/// <summary>Demo behavior only: records installations without loading assemblies or writing files.</summary>
public sealed partial class TestPluginLoader : ITestPluginClient
{
    private readonly ConcurrentDictionary<string, InstalledPlugin> _plugins = new();
    private int _benchmarkProbeEntries;

    public async ValueTask<int> BenchmarkLengthAsync(
        byte[] payload,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (payload.Length == BenchmarkPayload.HoldBytes)
            await Host.HoldBenchmarkCallAsync(cancellationToken).ConfigureAwait(false);
        if (payload.Length == BenchmarkPayload.ProbeBytes)
            Interlocked.Increment(ref _benchmarkProbeEntries);
        return payload.Length;
    }

    public ValueTask<int> GetBenchmarkProbeEntriesAsync() =>
        ValueTask.FromResult(Volatile.Read(ref _benchmarkProbeEntries));

    public ValueTask<ProtocolValues> EchoValuesAsync(
        ProtocolValues values,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(values);
    }

    public async Task<InstalledPlugin> InstallAsync(
        PluginManifest plugin,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plugin.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(plugin.DisplayName);

        string directory = await Host.GetPluginDirectoryAsync(plugin.Id, cancellationToken);
        InstalledPlugin installed = new(plugin.Id, directory);
        cancellationToken.ThrowIfCancellationRequested();
        _plugins[plugin.Id] = installed;

        // Await a reverse call while the original host -> loader call is still pending.
        // The host may re-enter this loader from its progress handler.
        await Host.ReportProgressAsync(new(plugin.Id, Percent: 100), cancellationToken);
        return installed;
    }

    public Task<LoaderResult<StrategyStarted>> StartStrategyAsync(
        StrategyRequest request,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        LoaderResult<StrategyStarted> result = _plugins.ContainsKey(request.PluginId)
            ? LoaderResult<StrategyStarted>.Success(new(request.PluginId, request.StrategyId))
            : LoaderResult<StrategyStarted>.Failure(new());
        return Task.FromResult(result);
    }
}
