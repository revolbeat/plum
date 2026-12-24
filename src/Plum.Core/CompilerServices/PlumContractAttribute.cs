namespace Revolbeat.Plum.Core.CompilerServices;

/// <summary>Stable wire identity and source-declared serializer context for a marker contract.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class PlumContractAttribute(string id, uint version, Type serializerContext)
    : Attribute
{
    public string Id { get; } = id;
    public uint Version { get; } = version;
    public Type SerializerContext { get; } = serializerContext;
}

/// <summary>Stable, nonzero operation ID within a contract, including inherited methods.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class PlumOperationAttribute(uint id) : Attribute
{
    public uint Id { get; } = id;
}

/// <summary>Version of an opaque custom formatter's wire format; advance it when formatter behavior changes.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PlumFormatterSchemaAttribute(uint version, params Type[] dependencies)
    : Attribute
{
    public uint Version { get; } = version;
    public Type[] Dependencies { get; } = dependencies;
}
