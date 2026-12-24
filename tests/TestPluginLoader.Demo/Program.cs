using System.Runtime.CompilerServices;
using Polyester;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;
using TestPluginLoader.Contract;
using TestPluginLoader.Contract.Errors;
using TestPluginLoader.Contract.Models;

bool benchmark = args is [_, "--benchmark"];
if (args.Length != 1 && !benchmark)
    throw new ArgumentException(
        "Pass the managed TestPluginLoader.dll path and optionally --benchmark."
    );
if (RuntimeFeature.IsDynamicCodeSupported)
    throw new InvalidOperationException("Run the published NativeAOT demo executable.");
string loader = Path.GetFullPath(args[0]);
Plum plum = new();
GreatWorkDemoHostApi host = new();
PlumResult<PlumConnection<ITestPluginClient>> result = await plum.ConnectAsync(
    host,
    binding: ITestPluginClientBindings.Instance,
    options: new PlumLoaderOptions
    {
        AssemblyPath = loader,
        RuntimeConfigPath = Path.ChangeExtension(loader, ".runtimeconfig.json"),
    }
);
if (result is Failure<PlumError>(var error))
{
    for (Polyester.Error.IError? cause = error; cause is not null; cause = cause.Source)
        Console.Error.WriteLine(cause);
    return 1;
}
if (
    result
    is not Success<PlumConnection<ITestPluginClient>>
    (PlumConnection<ITestPluginClient> connected)
)
    throw new InvalidOperationException("Uninitialized connection result.");
await using PlumConnection<ITestPluginClient> connection = connected;
host.Client = connection.Client;
if (benchmark)
{
    await RpcRequestBenchmark.RunAsync(connection.Client, host);
    return 0;
}
Task<InstalledPlugin>[] calls =
[
    .. Enumerable
        .Range(0, 16)
        .Select(index =>
            connection.Client.InstallAsync(
                new PluginManifest($"plugin-音楽-{index}", "Generated MemoryPack demo")
            )
        ),
];
InstalledPlugin[] installed = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(15));
for (int index = 0; index < installed.Length; index++)
    Require(
        installed[index]
            == new InstalledPlugin(
                $"plugin-音楽-{index}",
                Path.Combine("demo-plugins", $"plugin-音楽-{index}")
            ),
        "Typed DTO/correlation failed."
    );
Require(host.ReentrantCalls == 16, "Nested reverse calls did not re-enter the loader.");
Console.WriteLine("PASS GeneratedTypedDuplexAndReentry (16 concurrent installations)");
LoaderResult<StrategyStarted> started = await connection.Client.StartStrategyAsync(
    new(installed[0].Id, "strategy")
);
Require(
    started.Value is Success<StrategyStarted>(StrategyStarted value)
        && value.StrategyId == "strategy",
    "Typed success union failed."
);
LoaderResult<StrategyStarted> missing = await connection.Client.StartStrategyAsync(
    new("missing", "strategy")
);
Require(missing.Value is Failure<TestPluginLoaderError>, "Typed business failure union failed.");
Console.WriteLine("PASS GeneratedMemoryPackResultUnions");
ProtocolValues values = new()
{
    Plugins = [new("音楽", "nested DTO")],
    Counts = new() { ["items"] = [1, -2, int.MaxValue] },
    Timestamp = new DateTime(2026, 10, 31, 1, 2, 3, DateTimeKind.Utc),
    Instant = new DateTimeOffset(2026, 10, 31, 9, 2, 3, TimeSpan.FromHours(8)),
    Date = new DateOnly(2026, 10, 31),
    Time = new TimeOnly(12, 34),
    Duration = TimeSpan.FromTicks(12345),
    Id = Guid.NewGuid(),
    Amount = 123.456m,
    Fraction = (Half)0.25,
    Signed = Int128.MinValue,
    Unsigned = UInt128.MaxValue,
    Large = System.Numerics.BigInteger.Pow(2, 256),
    Text = null,
    Optional = 42,
    Bytes = [0, 1, 255],
};
ProtocolValues echoed = await connection.Client.EchoValuesAsync(values);
ProtocolSerializationContext serialization = new();
Require(
    MemoryPack
        .MemoryPackSerializer.Serialize(values, serialization.GetTypeInfo<ProtocolValues>())
        .AsSpan()
        .SequenceEqual(
            MemoryPack.MemoryPackSerializer.Serialize(
                echoed,
                serialization.GetTypeInfo<ProtocolValues>()
            )
        ),
    "Built-in and nested collection payloads changed during round trip."
);
Console.WriteLine("PASS GeneratedBuiltinsCollectionsAndDateTime");
int previousCalls = host.DirectoryCalls;
using (CancellationTokenSource canceled = new())
{
    canceled.Cancel();
    bool observed = false;
    try
    {
        await connection.Client.InstallAsync(new("pre-canceled", "demo"), canceled.Token);
    }
    catch (OperationCanceledException exception)
    {
        observed = exception.CancellationToken == canceled.Token;
    }
    Require(
        observed && host.DirectoryCalls == previousCalls,
        "Pre-canceled invocation reached the remote handler."
    );
}
host.PauseRequests = true;
using (CancellationTokenSource cancellation = new())
{
    Task<InstalledPlugin> paused = connection.Client.InstallAsync(
        new("cancel", "demo"),
        cancellation.Token
    );
    await host.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
    cancellation.Cancel();
    bool observed = false;
    try
    {
        await paused.WaitAsync(TimeSpan.FromSeconds(10));
    }
    catch (OperationCanceledException exception)
    {
        observed = exception.CancellationToken == cancellation.Token;
    }
    Require(observed, "Caller cancellation token was not preserved.");
    await host.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
}
Console.WriteLine("PASS GeneratedRemoteCancellationAndNestedPropagation");
return 0;

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
