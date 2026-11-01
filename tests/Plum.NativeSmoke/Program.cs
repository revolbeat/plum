using System.Runtime.CompilerServices;
using System.Text;
using Plum.NativeSmoke;
using Polyester;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;
using Universe.Hosting.HostFxr.Errors;

if (args.Length != 1)
    throw new ArgumentException("Pass the absolute path to Plum.NativeFixture.dll.");
if (RuntimeFeature.IsDynamicCodeSupported)
    throw new InvalidOperationException("Run the published NativeAOT executable, not dotnet run.");

string assembly = Path.GetFullPath(args[0]);
string renamed = Path.Combine(Path.GetDirectoryName(assembly)!, "renamed-plum-fixture.dll");
File.Copy(assembly, renamed, overwrite: true);
try
{
    var options = new PlumLoaderOptions
    {
        AssemblyPath = renamed,
        RuntimeConfigPath = Path.ChangeExtension(assembly, ".runtimeconfig.json"),
        Limits = new()
        {
            MaxFrameBytes = 2 * 1024 * 1024,
            MaxQueuedBytes = 8 * 1024 * 1024,
            MaxQueuedFrames = 64,
        },
    };
    var baseline = SmokeProtocol.Manifest;
    string invalidConfig = Path.Combine(
        Path.GetTempPath(),
        $"plum-invalid-{Guid.NewGuid():N}.runtimeconfig.json"
    );
    try
    {
        await File.WriteAllTextAsync(invalidConfig, "{");
        var invalidRuntime = await PlumNativeHost.ConnectAsync(
            baseline,
            options with
            {
                RuntimeConfigPath = invalidConfig,
            }
        );
        Require(
            invalidRuntime.Value is Failure<PlumError>(var runtimeError)
                && runtimeError.Value is RuntimeFailure { Source: HostFxrError },
            "Invalid runtime configuration must retain the typed HostFXR failure."
        );
    }
    finally
    {
        File.Delete(invalidConfig);
    }
    Console.WriteLine("PASS NativeRuntimeFailureReturnsTypedResult");
    var mismatch = new PlumProtocolManifest(
        baseline.HostContractId,
        baseline.HostVersion,
        baseline.ClientContractId,
        baseline.ClientVersion,
        new string('0', 64),
        baseline.SerializerProfile
    );
    var rejected = await PlumNativeHost.ConnectAsync(mismatch, options);
    Require(
        rejected.Value is Failure<PlumError>(var failure)
            && failure.Value is ProtocolMismatchFailure,
        "Manifest mismatch must return a typed failure result."
    );
    Console.WriteLine("PASS NativeManifestMismatchRejected");

    ulong previousSession = 0;
    for (int session = 0; session < 3; session++)
    {
        var connected = await PlumNativeHost.ConnectAsync(baseline, options);
        if (connected.Value is not Success<PlumNativeConnection>(var connectedValue))
            throw new InvalidOperationException($"Expected a successful connection: {connected}");
        await using var connection = connectedValue;
        var peer = connection.Peer;
        Require(
            peer.Endpoint.SessionId > previousSession,
            "Each connection needs a fresh session."
        );
        previousSession = peer.Endpoint.SessionId;
        Require(
            peer.Limits.MaxFrameBytes == 1024 * 1024 && peer.Limits.MaxQueuedFrames == 32,
            "Limits must be negotiated."
        );
        var notice = await Read(peer);
        Require(
            notice.Kind == PlumFrameKind.Request
                && notice.RequestId == 1
                && notice.Payload.Span.SequenceEqual("loader-ready"u8),
            "Missing loader callback."
        );
        Send(
            peer,
            new(
                PlumFrameKind.Response,
                peer.Endpoint.SessionId,
                notice.RequestId,
                Payload: "host-ack"u8.ToArray()
            )
        );
        Require(
            (await Read(peer)).Payload.Span.SequenceEqual("callback-confirmed"u8),
            "Host callback reply not received."
        );

        Send(peer, new(PlumFrameKind.Request, peer.Endpoint.SessionId, 1, 3));
        Require(
            (await Read(peer)).Payload.Span.SequenceEqual("CoreCLR"u8),
            "Loader must execute on CoreCLR."
        );
        for (ulong request = 2; request < 34; request++)
        {
            byte[] payload = Encoding.UTF8.GetBytes(
                $"NativeAOT ↔ CoreCLR 音楽 {session}/{request}"
            );
            Send(
                peer,
                new(PlumFrameKind.Request, peer.Endpoint.SessionId, request, 1, Payload: payload)
            );
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var response = await Read(peer);
            Require(
                response.Kind == PlumFrameKind.Response
                    && response.RequestId == request
                    && response.Payload.Span.SequenceEqual(payload),
                "GC-stressed duplex round trip failed."
            );
        }
        var stale = peer.Endpoint;
        await connection.DisposeAsync();
        Require(peer.Failure is null, "Graceful shutdown failed.");
        Require(
            InvokeLate(stale) == (int)PlumNativeStatus.Closed,
            "Late callback must return Closed."
        );
    }
    Console.WriteLine("PASS NativeDuplexUnderGcPressure (96 round trips, 3 sessions)");
    Console.WriteLine("PASS NativeCloseAndLateCallback");
    Console.WriteLine("PASS RenamedLoaderAssemblyIdentity");
}
finally
{
    // CoreCLR may retain a file mapping until process exit on Windows.
    try
    {
        File.Delete(renamed);
    }
    catch (IOException) { }
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void Send(PlumNativePeer peer, PlumFrame frame)
{
    var status = peer.TrySend(frame);
    Require(status == PlumNativeStatus.Accepted, $"Frame was rejected: {status}.");
}

static Task<PlumFrame> Read(PlumNativePeer peer) =>
    peer.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

static unsafe int InvokeLate(PlumNativeEndpoint endpoint) =>
    ((delegate* unmanaged[Cdecl]<nuint, byte*, uint, int>)endpoint.Receive)(
        endpoint.Cookie,
        null,
        0
    );
