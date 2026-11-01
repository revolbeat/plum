using MemoryPack;
using Polyester.Error;

namespace TestPluginLoader.Protocol.Errors;

[MemoryPackable]
public readonly partial struct TestPluginLoaderError : IError
{
    public override string ToString() => "LoaderError";
}
