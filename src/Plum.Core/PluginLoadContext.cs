using System.Reflection;
using System.Runtime.Loader;

namespace Revolbeat.Plum.Core;

public sealed class PluginLoadContext(string pluginPath) : AssemblyLoadContext(isCollectible: true)
{
    const string Abstractions = "Revolbeat.Plum.Abstractions";
    private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name == Abstractions)
        {
            return Assembly.Load(assemblyName);
        }

        string? path = _resolver.ResolveAssemblyToPath(assemblyName);

        return path != null ? LoadFromAssemblyPath(path) : null;
    }
}
