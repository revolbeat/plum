using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Revolbeat.Plum.Core.Rpc;
using TestPluginLoader.Contract;

internal static class RpcRequestBenchmark
{
    private const int OutgoingLimit = 128;
    private const int MinimumAttempts = 1_000;
    private const int LastLatencyBucket = 100_000;
    private static readonly double MicrosecondsPerTick = 1_000_000.0 / Stopwatch.Frequency;

    public static async Task RunAsync(ITestPluginClient client, GreatWorkDemoHostApi host)
    {
        Console.WriteLine($"# NativeAOT host {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine(
            "scenario,payload_bytes,concurrency,seconds,attempts,successes,busy,host_allocated_bytes,"
                + "host_bytes_per_attempt,success_per_second,success_p50_us,success_p99_us,"
                + "busy_p50_us,busy_p99_us,held_calls,probe_handler_entries"
        );
        await RunScenarioAsync(client, "small-c1", new byte[64], 1);
        await RunScenarioAsync(client, "small-c16", new byte[64], 16);
        await RunScenarioAsync(client, "large-c1", new byte[1024 * 1024], 1);

        byte[] holdPayload = new byte[BenchmarkPayload.HoldBytes];
        byte[] probePayload = new byte[BenchmarkPayload.ProbeBytes];
        int before = await client
            .GetBenchmarkProbeEntriesAsync()
            .AsTask()
            .WaitAsync(TimeSpan.FromSeconds(10));
        using CancellationTokenSource setupDeadline = new(TimeSpan.FromSeconds(30));
        List<Task<int>> held = new(OutgoingLimit);
        Measurement saturated;
        try
        {
            // Wait for each remote handler to call back before submitting the next request.
            // Both ends then hold exactly 128 accepted calls without flooding the request queue.
            for (int index = 0; index < OutgoingLimit; index++)
            {
                Task<int> call = client
                    .BenchmarkLengthAsync(holdPayload, setupDeadline.Token)
                    .AsTask();
                held.Add(call);
                await host.BenchmarkEntries.WaitAsync(setupDeadline.Token);
                if (call.IsCompleted)
                    throw new InvalidOperationException("A held request completed during setup.");
            }
            setupDeadline.CancelAfter(Timeout.InfiniteTimeSpan);
            if (held.Any(static call => call.IsCompleted))
                throw new InvalidOperationException("The outgoing table is not full.");

            Measurement warm = await MeasureAsync(
                client,
                probePayload,
                1,
                TimeSpan.FromSeconds(2),
                0
            );
            saturated = await MeasureAsync(
                client,
                probePayload,
                1,
                TimeSpan.FromSeconds(5),
                MinimumAttempts
            );
            if (
                warm.Successes != 0
                || saturated.Successes != 0
                || held.Any(static call => call.IsCompleted)
            )
                throw new InvalidOperationException("The outgoing table did not stay full.");
        }
        finally
        {
            host.ReleaseBenchmarkCalls.TrySetResult();
            int[] lengths = await Task.WhenAll(held).WaitAsync(TimeSpan.FromSeconds(15));
            if (lengths.Any(static length => length != BenchmarkPayload.HoldBytes))
                throw new InvalidOperationException(
                    "A held request returned an unexpected length."
                );
        }
        int entries =
            await client
                .GetBenchmarkProbeEntriesAsync()
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10)) - before;
        WriteMeasurement("saturated", probePayload.Length, 1, saturated, held.Count, entries);
        if (entries != 0)
            throw new InvalidOperationException("A saturated probe entered the remote handler.");
    }

    private static async Task RunScenarioAsync(
        ITestPluginClient client,
        string name,
        byte[] payload,
        int concurrency
    )
    {
        await MeasureAsync(client, payload, concurrency, TimeSpan.FromSeconds(2), 0);
        Measurement result = await MeasureAsync(
            client,
            payload,
            concurrency,
            TimeSpan.FromSeconds(5),
            MinimumAttempts
        );
        if (result.Successes == 0)
            throw new InvalidOperationException("No requests succeeded.");
        WriteMeasurement(name, payload.Length, concurrency, result, 0, 0);
    }

    private static async Task<Measurement> MeasureAsync(
        ITestPluginClient client,
        byte[] payload,
        int concurrency,
        TimeSpan duration,
        int minAttempts
    )
    {
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Worker[] workers = new Worker[concurrency];
        Task[] tasks = new Task[concurrency];
        int minPerWorker = (minAttempts + concurrency - 1) / concurrency;
        long end = 0;
        for (int index = 0; index < concurrency; index++)
        {
            Worker worker = new();
            workers[index] = worker;
            tasks[index] = RunWorkerAsync(worker);
        }
        Task completion = Task.WhenAll(tasks);
        long before = GC.GetTotalAllocatedBytes(precise: true);
        long beginning = Stopwatch.GetTimestamp();
        end = beginning + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        start.SetResult();
        await completion.WaitAsync(TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(beginning);
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        return new Measurement(elapsed, allocated, workers);

        async Task RunWorkerAsync(Worker worker)
        {
            await start.Task.ConfigureAwait(false);
            int attempts = 0;
            do
            {
                long callStart = Stopwatch.GetTimestamp();
                try
                {
                    int length = await client.BenchmarkLengthAsync(payload).ConfigureAwait(false);
                    long elapsedTicks = Stopwatch.GetTimestamp() - callStart;
                    if (length != payload.Length)
                        throw new InvalidOperationException(
                            "The remote length did not match the request."
                        );
                    worker.Record(worker.Success, elapsedTicks);
                }
                catch (PlumInvocationException exception)
                    when (exception.Error.Code == PlumRpcFaultCode.Busy)
                {
                    worker.Record(worker.Busy, Stopwatch.GetTimestamp() - callStart);
                }
                attempts++;
            } while (attempts < minPerWorker || Stopwatch.GetTimestamp() < end);
        }
    }

    private static void WriteMeasurement(
        string name,
        int bytes,
        int concurrency,
        Measurement measurement,
        int held,
        int entries
    )
    {
        long successes = measurement.Successes;
        long busy = measurement.Workers.Sum(static worker => worker.Busy.Sum());
        long attempts = successes + busy;
        double seconds = measurement.Elapsed.TotalSeconds;
        string counts = FormattableString.Invariant(
            $"{name},{bytes},{concurrency},{seconds:F6},{attempts},{successes},{busy},{measurement.Allocated}"
        );
        string rates = FormattableString.Invariant(
            $",{(double)measurement.Allocated / attempts:F2},{successes / seconds:F2}"
        );
        Console.WriteLine(
            counts
                + rates
                + ","
                + Percentile(measurement, false, successes, 50)
                + ","
                + Percentile(measurement, false, successes, 99)
                + ","
                + Percentile(measurement, true, busy, 50)
                + ","
                + Percentile(measurement, true, busy, 99)
                + FormattableString.Invariant($",{held},{entries}")
        );
    }

    private static string Percentile(
        Measurement measurement,
        bool busy,
        long samples,
        int percentile
    )
    {
        if (samples == 0)
            return "";
        long rank = (samples * percentile + 99) / 100;
        for (int bucket = 0; bucket < LastLatencyBucket; bucket++)
        {
            foreach (Worker worker in measurement.Workers)
                rank -= (busy ? worker.Busy : worker.Success)[bucket];
            if (rank <= 0)
                return (bucket + 1).ToString(CultureInfo.InvariantCulture);
        }
        return ">=100000";
    }

    private sealed class Worker
    {
        public long[] Success { get; } = new long[LastLatencyBucket + 1];
        public long[] Busy { get; } = new long[LastLatencyBucket + 1];

        public void Record(long[] histogram, long ticks) =>
            histogram[Math.Min((int)(ticks * MicrosecondsPerTick), LastLatencyBucket)]++;
    }

    private sealed record Measurement(TimeSpan Elapsed, long Allocated, Worker[] Workers)
    {
        public long Successes => Workers.Sum(static worker => worker.Success.Sum());
    }
}
