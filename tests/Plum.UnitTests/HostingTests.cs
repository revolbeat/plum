using NUnit.Framework;
using Polyester;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;
using Revolbeat.Plum.PluginLoader;

namespace Plum.UnitTests;

[TestFixture]
public class HostingTests
{
    [Test]
    public void BootstrapIdentityComesFromMetadataAfterRename()
    {
        string original = typeof(PlumNativeHost).Assembly.Location;
        string renamed = Path.Combine(Path.GetTempPath(), $"plum-renamed-{Guid.NewGuid():N}.dll");
        try
        {
            File.Copy(original, renamed);
            var metadata = PlumNativeHost.ReadBootstrapTypeName(renamed);
            Assert.That(metadata.Value, Is.TypeOf<Success<string>>());
            string name = ((Success<string>)metadata.Value).Value;
            Assert.That(
                name,
                Is.EqualTo(
                    $"Revolbeat.Plum.Generated.PlumBootstrap, {typeof(PlumNativeHost).Assembly.FullName}"
                )
            );
        }
        finally
        {
            File.Delete(renamed);
        }
    }

    [Test]
    public async Task MissingLoaderReturnsTypedFailureWithoutStartingRuntime()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"plum-missing-{Guid.NewGuid():N}.dll");
        var result = await PlumNativeHost.ConnectAsync(
            Manifests.Create(),
            new() { AssemblyPath = missing, RuntimeConfigPath = missing + ".runtimeconfig.json" }
        );
        Assert.That(result.IsSuccessful, Is.False);
        Assert.That(result.Value, Is.TypeOf<Failure<PlumError>>());
        var error = ((Failure<PlumError>)result.Value).Error;
        Assert.That(error.Value, Is.EqualTo(new LoaderFailure(missing, "find assembly")));
    }

    [Test]
    public async Task InvalidManagedAssemblyReturnsTypedFailureWithoutStartingRuntime()
    {
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "not a PE image");
            var result = await PlumNativeHost.ConnectAsync(
                Manifests.Create(),
                new() { AssemblyPath = path, RuntimeConfigPath = path }
            );
            Assert.That(result.IsSuccessful, Is.False);
            Assert.That(result.Value, Is.TypeOf<Failure<PlumError>>());
            var error = ((Failure<PlumError>)result.Value).Error;
            Assert.That(error.Value, Is.TypeOf<LoaderFailure>());
            var loader = (LoaderFailure)error.Value;
            Assert.That(loader.Path, Is.EqualTo(path));
            Assert.That(loader.Operation, Is.EqualTo("read assembly metadata"));
            Assert.That(loader.Source, Is.TypeOf<ConnectionFailureDetail>());
            Assert.That(loader.Source.ToString(), Is.Not.Empty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task MissingRuntimeConfigurationReturnsItsPathAsFailure()
    {
        string missing = Path.Combine(
            Path.GetTempPath(),
            $"plum-missing-{Guid.NewGuid():N}.runtimeconfig.json"
        );
        var result = await PlumNativeHost.ConnectAsync(
            Manifests.Create(),
            new()
            {
                AssemblyPath = typeof(PlumNativeHost).Assembly.Location,
                RuntimeConfigPath = missing,
            }
        );
        Assert.That(result.Value, Is.TypeOf<Failure<PlumError>>());
        var error = ((Failure<PlumError>)result.Value).Error;
        Assert.That(
            error.Value,
            Is.EqualTo(new LoaderFailure(missing, "find runtime configuration"))
        );
    }

    [TestCase(PlumNativeStatus.Closed)]
    [TestCase(PlumNativeStatus.Busy)]
    [TestCase(PlumNativeStatus.InvalidFrame)]
    [TestCase(PlumNativeStatus.InternalFailure)]
    public void BootstrapRejectionReturnsTheOriginalTransportStatus(PlumNativeStatus status)
    {
        var result = PlumNativeHost.Bootstrap((_, _) => (int)status, PlumNativeEndpoint.Empty);
        Assert.That(result.Value, Is.TypeOf<Failure<PlumError>>());
        var error = ((Failure<PlumError>)result.Value).Error;
        Assert.That(error.Value, Is.EqualTo(new TransportFailure(status)));
    }

    [Test]
    public void AcceptedBootstrapWithInvalidDescriptorReturnsProtocolFailure()
    {
        var result = PlumNativeHost.Bootstrap(
            (_, _) => (int)PlumNativeStatus.Accepted,
            PlumNativeEndpoint.Empty
        );
        Assert.That(result.Value, Is.TypeOf<Failure<PlumError>>());
        var error = ((Failure<PlumError>)result.Value).Error;
        Assert.That(error.Value, Is.TypeOf<ProtocolFailure>());
    }

    [Test]
    public void PreCanceledConnectDoesNotTouchRuntimeOrLoaderFiles()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var error = Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await PlumNativeHost.ConnectAsync(
                Manifests.Create(),
                new() { AssemblyPath = "missing.dll", RuntimeConfigPath = "missing.json" },
                source.Token
            )
        );
        Assert.That(error!.CancellationToken, Is.EqualTo(source.Token));
    }

    [Test]
    public unsafe void BootstrapRejectsInvalidDescriptorsWithoutOverwritingOutput()
    {
        PlumNativeEndpoint host = PlumNativeEndpoint.Empty;
        PlumNativeEndpoint loader = PlumNativeEndpoint.Empty;
        loader.Size = 8;
        int status = PlumLoaderBootstrap.Connect(
            (nint)(&host),
            (nint)(&loader),
            Manifests.Create(),
            out var peer
        );
        Assert.That(status, Is.EqualTo((int)PlumNativeStatus.InvalidFrame));
        Assert.That(peer, Is.Null);
        Assert.That(loader.Size, Is.EqualTo(8));
        Assert.That(loader.Receive, Is.EqualTo(nint.Zero));
        Assert.That(
            PlumLoaderBootstrap.Connect(0, 0, Manifests.Create(), out _),
            Is.EqualTo((int)PlumNativeStatus.InvalidFrame)
        );
    }
}
