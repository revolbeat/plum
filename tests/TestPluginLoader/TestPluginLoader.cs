using Polyester;
using Revolbeat.Plum.PluginLoader.Attributes;

namespace TestPluginLoader;

[Loader]
public class TestPluginLoader
{
    ///<summary></summary>
    public async Task<Result<Unit>> Install(string assemblyName)
    {
        return Unit.Instance;
    }
}
