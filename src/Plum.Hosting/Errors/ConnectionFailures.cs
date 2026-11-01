using Failure.CompilerServices;
using Polyester.Error;
using Revolbeat.Plum.Core.Bridge;

namespace Revolbeat.Plum.Hosting.Errors;

[Failure("Could not {Operation} for managed loader '{Path}'.")]
[FailureImpl]
public readonly partial record struct LoaderFailure(
    string Path,
    string Operation,
    IError? Source = null
);

[Failure("Could not {Operation} for the managed runtime.")]
[FailureImpl]
public readonly partial record struct RuntimeFailure(string Operation, IError? Source = null);

[Failure("Protocol manifest mismatch: {Detail}")]
[FailureImpl]
public readonly partial record struct ProtocolMismatchFailure(string Detail);

[Failure("Invalid Plum protocol: {Detail}")]
[FailureImpl]
public readonly partial record struct ProtocolFailure(string Detail);

[Failure("The remote endpoint rejected the frame: {Status}.")]
[FailureImpl]
public readonly partial record struct TransportFailure(PlumNativeStatus Status);

[Failure("Plum connection timed out: {Detail}")]
[FailureImpl]
public readonly partial record struct ConnectionTimeout(string Detail);

/// <summary>Diagnostic detail from an external API, retained as a leaf in a typed cause chain.</summary>
[Failure("{Detail}")]
[FailureImpl]
public sealed partial record ConnectionFailureDetail(string Detail);
