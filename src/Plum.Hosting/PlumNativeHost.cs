using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Polyester;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Hosting.Errors;
using Universe.Hosting.HostFxr;
using Universe.Hosting.NetHost;

namespace Revolbeat.Plum.Hosting;

/// <summary>NativeAOT connector for Plum's frame transport. Negotiation precedes exposure to callers.</summary>
public static class PlumNativeHost
{
    private static readonly Lock RuntimeSync = new();

    // CoreCLR cannot be unloaded. Keep hostfxr alive across disposed and failed sessions.
    private static HostFxr? s_runtime;

    private static PlumResult<HostFxr> GetRuntime(string assemblyPath)
    {
        lock (RuntimeSync)
        {
            if (s_runtime is not null)
                return PlumResult<HostFxr>.Success(s_runtime);
            var path = NetHost.GetHostFxrPath(
                new GetHostFxrParameters { AssemblyPath = assemblyPath }
            );
            if (path.TryFailure(out var error))
                return PlumResult<HostFxr>.Failure(new RuntimeFailure("locate hostfxr", error));
            if (!path.TrySuccess(out var value))
                throw new InvalidOperationException("NetHost returned an uninitialized result.");
            s_runtime = new HostFxr(value);
            return PlumResult<HostFxr>.Success(s_runtime);
        }
    }

    /// <summary>
    /// Returns expected loader, runtime, and negotiation failures as typed results.
    /// Invalid arguments and caller cancellation retain standard .NET exception semantics.
    /// </summary>
    public static async ValueTask<PlumResult<PlumNativeConnection>> ConnectAsync(
        PlumProtocolManifest manifest,
        PlumLoaderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        PlumNativeEndpoint.EnsureSupportedPlatform();
        HostFxrHandle? context = null;
        PlumNativePeer? peer = null;
        bool transferred = false;
        bool initializingRuntime = false;
        try
        {
            var validation = options.Validate();
            if (validation.Value is Failure<PlumError>(var validationError))
                return PlumResult<PlumNativeConnection>.Failure(validationError);
            if (validation.Value is not Success<Unit>)
                throw new InvalidOperationException(
                    "Loader validation returned an uninitialized result."
                );
            var metadata = ReadBootstrapTypeName(options.AssemblyPath);
            if (metadata.Value is Failure<PlumError>(var metadataError))
                return PlumResult<PlumNativeConnection>.Failure(metadataError);
            if (metadata.Value is not Success<string>(var typeName))
                throw new InvalidOperationException(
                    "Metadata lookup returned an uninitialized result."
                );
            initializingRuntime = true;
            var runtimeResult = GetRuntime(options.AssemblyPath);
            if (runtimeResult.Value is Failure<PlumError>(var runtimeError))
                return PlumResult<PlumNativeConnection>.Failure(runtimeError);
            if (runtimeResult.Value is not Success<HostFxr>(var runtime))
                throw new InvalidOperationException(
                    "Runtime discovery returned an uninitialized result."
                );
            var initialized = runtime.InitializeForRuntimeConfig(options.RuntimeConfigPath);
            if (initialized.TryFailure(out var initializationError))
                return PlumResult<PlumNativeConnection>.Failure(
                    new RuntimeFailure("initialize loader runtime", initializationError)
                );
            if (!initialized.TrySuccess(out context))
                throw new InvalidOperationException(
                    "HostFXR returned an uninitialized context result."
                );
            var loaded = context.LoadAssemblyAndGetDelegate<PlumConnectCallback>(
                options.AssemblyPath,
                typeName,
                PlumNativeEndpoint.BootstrapMethod,
                "Revolbeat.Plum.Core.Bridge.PlumConnectCallback, Revolbeat.Plum.Core"
            );
            if (loaded.TryFailure(out var entryError))
                return PlumResult<PlumNativeConnection>.Failure(
                    new LoaderFailure(options.AssemblyPath, "resolve entry point", entryError)
                );
            if (!loaded.TrySuccess(out var connect))
                throw new InvalidOperationException(
                    "HostFXR returned an uninitialized delegate result."
                );
            cancellationToken.ThrowIfCancellationRequested();
            peer = PlumNativePeer.CreateHost(
                manifest,
                options.Limits,
                options.HandshakeTimeout,
                options.ShutdownTimeout
            );
            var bootstrap = Bootstrap(connect, peer.Endpoint);
            if (bootstrap.Value is Failure<PlumError>(var bootstrapError))
                return PlumResult<PlumNativeConnection>.Failure(bootstrapError);
            if (bootstrap.Value is not Success<PlumNativeEndpoint>(var endpoint))
                throw new InvalidOperationException("Bootstrap returned an uninitialized result.");
            peer.Start(endpoint);
            await peer.Ready.WaitAsync(cancellationToken).ConfigureAwait(false);
            var connection = new PlumNativeConnection(peer, context);
            transferred = true;
            return PlumResult<PlumNativeConnection>.Success(connection);
        }
        catch (Exception error)
            when (error
                    is PlumProtocolException
                        or ObjectDisposedException
                        or TimeoutException
                        or IOException
                        or BadImageFormatException
                        or DllNotFoundException
                        or EntryPointNotFoundException
                        or UnauthorizedAccessException
            )
        {
            // Task/channel and external runtime APIs signal faults with exceptions.
            // Convert them once at this boundary, preserving structured transport status.
            PlumError failure = error switch
            {
                PlumProtocolMismatchException mismatch => new ProtocolMismatchFailure(
                    mismatch.Message
                ),
                PlumTransportException transport => new TransportFailure(transport.Status),
                PlumProtocolException protocol => new ProtocolFailure(protocol.Message),
                TimeoutException timeout => new ConnectionTimeout(timeout.Message),
                ObjectDisposedException => new ProtocolFailure(
                    "The peer closed before connection initialization completed."
                ),
                _ when initializingRuntime => new RuntimeFailure(
                    "initialize loader runtime",
                    new ConnectionFailureDetail(error.Message)
                ),
                _ => new LoaderFailure(
                    options.AssemblyPath,
                    "read assembly metadata",
                    new ConnectionFailureDetail(error.Message)
                ),
            };
            return PlumResult<PlumNativeConnection>.Failure(failure);
        }
        finally
        {
            if (!transferred)
            {
                try
                {
                    if (peer is not null)
                    {
                        try
                        {
                            await peer.DisposeAsync().ConfigureAwait(false);
                        }
                        // The primary failure/cancellation wins; the peer records its cleanup failure.
                        catch (TimeoutException) { }
                    }
                }
                finally
                {
                    context?.Dispose();
                }
            }
        }
    }

    internal static unsafe PlumResult<PlumNativeEndpoint> Bootstrap(
        PlumConnectCallback connect,
        PlumNativeEndpoint host
    )
    {
        var loader = PlumNativeEndpoint.Empty;
        var status = (PlumNativeStatus)connect((nint)(&host), (nint)(&loader));
        if (status != PlumNativeStatus.Accepted)
            return PlumResult<PlumNativeEndpoint>.Failure(new TransportFailure(status));
        if (!loader.IsValid || loader.SessionId != host.SessionId)
            return PlumResult<PlumNativeEndpoint>.Failure(
                new ProtocolFailure("Invalid loader endpoint descriptor.")
            );
        return PlumResult<PlumNativeEndpoint>.Success(loader);
    }

    internal static PlumResult<string> ReadBootstrapTypeName(string assemblyPath)
    {
        try
        {
            using var file = File.OpenRead(assemblyPath);
            using var pe = new PEReader(file);
            if (!pe.HasMetadata)
                return PlumResult<string>.Failure(
                    new LoaderFailure(
                        assemblyPath,
                        "read assembly metadata",
                        new ConnectionFailureDetail("The loader must be a managed assembly.")
                    )
                );
            var metadata = pe.GetMetadataReader();
            if (!metadata.IsAssembly)
                return PlumResult<string>.Failure(
                    new LoaderFailure(
                        assemblyPath,
                        "read assembly metadata",
                        new ConnectionFailureDetail("The loader must contain an assembly manifest.")
                    )
                );
            var definition = metadata.GetAssemblyDefinition();
            var name = new AssemblyName
            {
                Name = metadata.GetString(definition.Name),
                Version = definition.Version,
                CultureName = definition.Culture.IsNil
                    ? ""
                    : metadata.GetString(definition.Culture),
            };
            if (!definition.PublicKey.IsNil)
                name.SetPublicKey(metadata.GetBlobBytes(definition.PublicKey));
            else
                name.SetPublicKeyToken([]);
            return PlumResult<string>.Success(
                $"{PlumNativeEndpoint.BootstrapType}, {name.FullName}"
            );
        }
        catch (Exception error)
            when (error is IOException or BadImageFormatException or UnauthorizedAccessException)
        {
            return PlumResult<string>.Failure(
                new LoaderFailure(
                    assemblyPath,
                    "read assembly metadata",
                    new ConnectionFailureDetail(error.Message)
                )
            );
        }
    }
}
