using System.Reflection;
using System.Runtime.Loader;

namespace Revolbeat.Plum.PluginLoader;

/// <summary>Collectible plugin dependencies with explicitly shared contract assemblies.</summary>
public sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly Dictionary<string, Assembly> _shared = [with(StringComparer.OrdinalIgnoreCase)];

    public PluginLoadContext(string pluginPath, IEnumerable<Assembly>? sharedAssemblies = null) : base(isCollectible: true)
    {
        _resolver = new(pluginPath);
        AddShared(typeof(Core.IPlumHostContractBase).Assembly);
        if (sharedAssemblies is not null)
            foreach (Assembly assembly in sharedAssemblies) AddShared(assembly);
    }

    private void AddShared(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (GetLoadContext(assembly) != Default)
            throw new ArgumentException("Shared contracts must belong to the default load context.", nameof(assembly));
        string name = assembly.GetName().Name ?? throw new ArgumentException("Shared assembly has no identity.", nameof(assembly));
        if (_shared.TryGetValue(name, out Assembly? existing) && existing != assembly)
            throw new ArgumentException("Conflicting shared assembly identities.", nameof(assembly));
        _shared[name] = assembly;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null && _shared.TryGetValue(assemblyName.Name, out Assembly? shared))
        {
            if (assemblyName.Version is not null && assemblyName.FullName != shared.FullName)
                throw new FileLoadException("The plugin references an incompatible shared contract assembly.", assemblyName.FullName);
            return shared;
        }
        string? path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? 0 : LoadUnmanagedDllFromPath(path);
    }
}