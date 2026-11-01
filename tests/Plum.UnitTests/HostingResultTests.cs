using NUnit.Framework;
using Polyester;
using Polyester.Error;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;

namespace Plum.UnitTests;

public sealed class HostingResultTests
{
    [Test]
    public void GeneratedResultFactoriesAndInterfaceExposeBothCases()
    {
        var success = PlumResult<int>.Success(42);
        IResult<int, PlumError, PlumResult<int>> successfulContract = success;
        Assert.That(success.IsSuccessful, Is.True);
        Assert.That(successfulContract.IsFailed, Is.False);
        Assert.That(success.Value, Is.EqualTo(new Success<int>(42)));

        PlumError failure = new ProtocolMismatchFailure("schema differs");
        var result = PlumResult<int>.Failure(failure);
        IResult<int, PlumError, PlumResult<int>> failedContract = result;
        Assert.That(result.IsSuccessful, Is.False);
        Assert.That(failedContract.IsFailed, Is.True);
        Assert.That(result.Value, Is.TypeOf<Failure<PlumError>>());
        Assert.That(((Failure<PlumError>)result.Value).Error, Is.EqualTo(failure));
    }

    [Test]
    public void SuccessfulNullRemainsDistinctFromAnUninitializedResult()
    {
        var success = PlumResult<string?>.Success(null);
        PlumResult<string?> uninitialized = default;
        Assert.That(success.IsSuccessful, Is.True);
        Assert.That(success.Value is Success<string?>(null), Is.True);
        Assert.That(uninitialized.IsSuccessful, Is.False);
        Assert.That(uninitialized.Value is Success<string?> or Failure<PlumError>, Is.False);
    }

    [Test]
    public void GeneratedFailureMessagesPreserveEachCaseAndItsLeafSource()
    {
        (PlumError Error, string Expected)[] cases =
        [
            (
                new LoaderFailure("loader.dll", "find assembly"),
                "Could not find assembly for managed loader 'loader.dll'."
            ),
            (
                new RuntimeFailure("locate hostfxr"),
                "Could not locate hostfxr for the managed runtime."
            ),
            (
                new ProtocolMismatchFailure("schema differs"),
                "Protocol manifest mismatch: schema differs"
            ),
            (new ProtocolFailure("bad frame"), "Invalid Plum protocol: bad frame"),
            (
                new TransportFailure(PlumNativeStatus.Busy),
                "The remote endpoint rejected the frame: Busy."
            ),
            (new ConnectionTimeout("handshake"), "Plum connection timed out: handshake"),
        ];
        foreach (var (error, expected) in cases)
        {
            IError root = error;
            Assert.That(root.ToString(), Is.EqualTo(expected));
            Assert.That(root.Source, Is.Null);
        }
    }

    [Test]
    public void ContextualFailureRetainsImmediateCauseWithoutRepeatingItsMessage()
    {
        var cause = new ConnectionFailureDetail("access denied");
        var contextual = new LoaderFailure("plugin.dll", "read assembly metadata", cause);
        PlumError error = contextual;
        IError root = error;
        Assert.That(root.Source, Is.SameAs(cause));
        Assert.That(root.Source.ToString(), Is.EqualTo("access denied"));
        Assert.That(root.Source.Source, Is.Null);
        Assert.That(root.ToString(), Does.Not.Contain("access denied"));
        Assert.That(
            contextual.Message,
            Is.EqualTo("Could not read assembly metadata for managed loader 'plugin.dll'.")
        );
    }
}
