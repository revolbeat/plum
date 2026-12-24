using MemoryPack;

namespace TestPluginLoader.Contract.Models;

[MemoryPackable]
public sealed partial record PluginManifest(string Id, string DisplayName);

[MemoryPackable]
public sealed partial record InstalledPlugin(string Id, string Directory);

[MemoryPackable]
public sealed partial record InstallProgress(string PluginId, int Percent);

[MemoryPackable]
public sealed partial record StrategyRequest(string PluginId, string StrategyId);

[MemoryPackable]
public sealed partial record StrategyStarted(string PluginId, string StrategyId);
