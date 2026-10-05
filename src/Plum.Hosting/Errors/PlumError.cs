using Failure.CompilerServices;

namespace Revolbeat.Plum.Hosting.Errors;

[Failure("Plum has error")]
[FailureImpl]
public readonly partial struct PlumError { }
