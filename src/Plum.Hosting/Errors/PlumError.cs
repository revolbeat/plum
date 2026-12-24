using Failure.CompilerServices;

namespace Revolbeat.Plum.Hosting.Errors;

/// <summary>Expected hosting failures. Each case retains its structured context and optional cause.</summary>
[FailureImpl(Transparent = true)]
public readonly partial union PlumError(
    LoaderFailure,
    RuntimeFailure,
    ProtocolMismatchFailure,
    ProtocolFailure,
    TransportFailure,
    ConnectionTimeout
);
