using Polyester;
using Polyester.CompilerServices;

namespace Revolbeat.Plum.Hosting;

/// <summary>A success value or an expected hosting failure. Extract cases through <c>Value</c>.</summary>
[NeverInstantiate]
[ResultImpl]
public readonly partial union PlumResult<TValue>(Success<TValue>, Failure<Errors.PlumError>);
