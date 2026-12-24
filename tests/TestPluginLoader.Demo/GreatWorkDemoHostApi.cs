using TestPluginLoader.Contract;
using TestPluginLoader.Contract.Models;

internal sealed class GreatWorkDemoHostApi : ITestPluginHost
{
    public ITestPluginClient? Client { get; set; }
    public int DirectoryCalls;
    public bool PauseRequests;
    public TaskCompletionSource Paused { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource CancellationObserved { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int ReentrantCalls;

    internal SemaphoreSlim BenchmarkEntries { get; } = new(0);
    internal TaskCompletionSource ReleaseBenchmarkCalls { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task HoldBenchmarkCallAsync(CancellationToken cancellationToken = default)
    {
        BenchmarkEntries.Release();
        return ReleaseBenchmarkCalls.Task.WaitAsync(cancellationToken);
    }

    public async Task<string> GetPluginDirectoryAsync(
        string pluginId,
        CancellationToken cancellationToken = default
    )
    {
        Interlocked.Increment(ref DirectoryCalls);
        if (PauseRequests)
        {
            Paused.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancellationObserved.TrySetResult();
                throw;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Path.Combine("demo-plugins", pluginId);
    }

    public async Task ReportProgressAsync(
        InstallProgress progress,
        CancellationToken cancellationToken = default
    )
    {
        if (Client is not null)
        {
            await Client
                .StartStrategyAsync(new(progress.PluginId, "callback-reentry"), cancellationToken)
                .ConfigureAwait(false);
            Interlocked.Increment(ref ReentrantCalls);
        }
    }
}
