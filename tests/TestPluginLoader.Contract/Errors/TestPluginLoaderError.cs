using MemoryPack;
using Polyester.Error;

namespace TestPluginLoader.Contract.Errors;

[MemoryPackable]
public readonly partial struct TestPluginLoaderError : IError
{
    public override string ToString() => "LoaderError";
}
