using Polyester;
using Polyester.CompilerServices;

namespace Revolbeat.Plum.Hosting;

[ResultImpl]
public readonly partial union PlumResult<TValue>(Success<TValue>, Failure<Errors.PlumError>);
