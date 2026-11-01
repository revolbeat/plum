# Error Handling

Use Polyester result unions and Failure-generated errors for expected failures.
The current hosting API returns `ValueTask<PlumResult<PlumNativeConnection>>`.
Its successful value owns the native peer and HostFXR context.

```csharp
using Polyester;
using Polyester.Error;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;

var result = await PlumNativeHost.ConnectAsync(manifest, options, cancellationToken);
switch (result.Value)
{
    case Success<PlumNativeConnection>(var connection):
        await using (connection)
        {
            // Use connection.Peer; typed business proxies are a later milestone.
        }
        break;
    case Failure<PlumError>(var error):
        // The union retains the concrete error and its structured fields.
        if (error.Value is LoaderFailure loader)
            Console.Error.WriteLine($"Loader path: {loader.Path}");
        for (IError? current = error; current is not null; current = current.Source)
            Console.Error.WriteLine(current.ToString());
        break;
    default:
        throw new InvalidOperationException("Uninitialized Plum result.");
}
```

`PlumResult<T>` uses `[ResultImpl]` with exactly `Success<T>, Failure<PlumError>`.
Use its generated `Success` and `Failure` factories and `IsSuccessful` property;
case-match `Value` to extract payloads. Custom result unions do not acquire the
built-in Result's `TrySuccess`, `TryFailure`, `OrThrow`, or composition helpers.
`IsFailed` belongs to the `IResult<T, PlumError, PlumResult<T>>` interface. A
successful null payload remains a success; `default` is an uninitialized union
and must not be treated as a populated failure.

`PlumError` uses `[FailureImpl(Transparent = true)]`. Each case implements `IError`
through `[FailureImpl]`, with a `[Failure]` message template. The union forwards
display and the immediate cause, avoiding an extra repeated context in a source
chain. It does not add a `Message` property. Individual cases expose generated
`Message`; use `ToString()` through `IError` when reporting a mixed chain.

| Case | Context |
| --- | --- |
| `LoaderFailure` | DLL/config path, failed operation, optional typed cause. |
| `RuntimeFailure` | Runtime operation and optional typed cause. |
| `ProtocolMismatchFailure` | Incompatible contract, schema, serializer, or architecture. |
| `ProtocolFailure` | Invalid descriptor or other protocol fault. |
| `TransportFailure` | Original native rejection status. |
| `ConnectionTimeout` | Operation/deadline detail. |

HostFXR/NetHost failures remain their original `IError` values. Platform file and
metadata APIs throw exceptions; at that boundary, `ConnectionFailureDetail`
retains their local diagnostic message as a leaf. Contextual messages describe
the failed operation without copying the cause's message. Error objects and
exceptions are local and never cross the native ABI as managed references.

Missing files, invalid assembly metadata, and rejected bootstrap statuses return
results directly. Exceptions remain for invalid arguments, generated Host binding
misuse, caller cancellation, and impossible uninitialized internal results.
The existing Core codec and peer APIs still signal faults through exceptions,
Tasks, channels, and `IAsyncDisposable`; the connector converts those faults to
typed results. Native callbacks catch faults and return ABI integer statuses.
This pass does not redesign the Core transport's public async failure contract.

The pinned Polyester and Failure packages already bundle their analyzers.
Keep analyzer assets enabled; do not add a separate generator NuGet package or
handwrite generated members. Changes are verified against the repository's
.NET 11 preview compiler and published NativeAOT smoke host.

The typed RPC layer returns generated `PlumRpcResult<T>`/`PlumRpcError` values at
its endpoint boundary. Ordinary business result unions remain serialized data.
Generated Task/ValueTask proxies adapt unexpected RPC faults to
`PlumInvocationException`, while caller cancellation preserves its token and
canceled-task semantics. Dispatchers sanitize unexpected handler exceptions and
return InvalidPayload for malformed segments, including trailing bytes inside a
segment. See the [typed milestone](../milestones/typed-rpc.md).
