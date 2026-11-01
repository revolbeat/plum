using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Revolbeat.Plum.SourceGenerator.Analysis;

internal sealed class OperationModel(IMethodSymbol method, uint id, ITypeSymbol? result, bool token)
{
    public IMethodSymbol Method { get; } = method;
    public uint Id { get; } = id;
    public ITypeSymbol? Result { get; } = result;
    public bool HasToken { get; } = token;
    public IEnumerable<IParameterSymbol> Data =>
        Method.Parameters.Where(parameter => !ContractAnalysis.IsToken(parameter.Type));
}

internal sealed class ContractModel(
    INamedTypeSymbol type,
    string id,
    uint version,
    INamedTypeSymbol context,
    List<OperationModel> methods
)
{
    public INamedTypeSymbol Type { get; } = type;
    public string Id { get; } = id;
    public uint Version { get; } = version;
    public INamedTypeSymbol Context { get; } = context;
    public List<OperationModel> Methods { get; } = methods;
}

internal static class ContractAnalysis
{
    internal static readonly DiagnosticDescriptor Shape = Rule("PLUM001", "Invalid Plum contract");
    internal static readonly DiagnosticDescriptor Method = Rule(
        "PLUM002",
        "Unsupported contract method"
    );
    internal static readonly DiagnosticDescriptor Token = Rule(
        "PLUM003",
        "Invalid cancellation token"
    );
    internal static readonly DiagnosticDescriptor Payload = Rule(
        "PLUM004",
        "Unsupported payload type"
    );
    internal static readonly DiagnosticDescriptor Packable = Rule(
        "PLUM005",
        "Custom payload must be MemoryPackable"
    );
    internal static readonly DiagnosticDescriptor Identity = Rule(
        "PLUM006",
        "Invalid protocol identity"
    );
    internal static readonly DiagnosticDescriptor Context = Rule(
        "PLUM007",
        "Invalid serialization context"
    );
    private const string ContractAttribute =
        "Revolbeat.Plum.Core.CompilerServices.PlumContractAttribute";
    private const string OperationAttribute =
        "Revolbeat.Plum.Core.CompilerServices.PlumOperationAttribute";

    internal static string Name(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    internal static bool IsToken(ITypeSymbol type) =>
        type.ToDisplayString() == "System.Threading.CancellationToken";

    private static DiagnosticDescriptor Rule(string id, string title) =>
        new(id, title, "{0}", "Plum", DiagnosticSeverity.Error, true);

    internal static AttributeData? Attribute(ISymbol type, string name) =>
        type.GetAttributes().FirstOrDefault(item => item.AttributeClass?.ToDisplayString() == name);

    internal static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol space) =>
        space
            .GetNamespaceMembers()
            .SelectMany(Types)
            .Concat(space.GetTypeMembers().SelectMany(Nested));

    private static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) =>
        new[] { type }.Concat(type.GetTypeMembers().SelectMany(Nested));

    internal static bool HasRole(INamedTypeSymbol type, string marker) =>
        type.AllInterfaces.Any(item =>
            item.OriginalDefinition.ToDisplayString() == marker
            && item.ContainingAssembly.Name == "Revolbeat.Plum.Core"
        );

    internal static IReadOnlyList<ContractModel> Analyze(
        Compilation compilation,
        Action<Diagnostic> report,
        CancellationToken cancellationToken
    )
    {
        List<ContractModel> models = [];
        foreach (
            INamedTypeSymbol type in Types(compilation.Assembly.GlobalNamespace)
                .Where(type => type.TypeKind == TypeKind.Interface)
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool host = HasRole(type, "Revolbeat.Plum.Core.IPlumHostContractBase");
            bool client = HasRole(type, "Revolbeat.Plum.Core.IPlumClientContractBase");
            if (!host && !client)
                continue;
            // The Core marker definitions carry no user contract.
            if (type.ContainingAssembly.Name == "Revolbeat.Plum.Core")
                continue;
            ContractModel? model = AnalyzeType(type, report, cancellationToken);
            if (model is not null)
                models.Add(model);
        }
        HashSet<string> duplicated = new(
            models
                .GroupBy(model => model.Id, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key),
            StringComparer.Ordinal
        );
        foreach (ContractModel model in models.Where(model => duplicated.Contains(model.Id)))
            report(
                Diagnostic.Create(
                    Identity,
                    model.Type.Locations.FirstOrDefault(location => location.IsInSource),
                    "Contract IDs must be unique within a protocol assembly."
                )
            );
        return models.Where(model => !duplicated.Contains(model.Id)).ToArray();
    }

    internal static ContractModel? AnalyzeType(
        INamedTypeSymbol type,
        Action<Diagnostic> report,
        CancellationToken cancellationToken
    )
    {
        bool invalid = false;
        void Error(DiagnosticDescriptor rule, ISymbol symbol, string message)
        {
            invalid = true;
            report(
                Diagnostic.Create(
                    rule,
                    symbol.Locations.FirstOrDefault(location => location.IsInSource),
                    message
                )
            );
        }
        bool host = HasRole(type, "Revolbeat.Plum.Core.IPlumHostContractBase");
        bool client = HasRole(type, "Revolbeat.Plum.Core.IPlumClientContractBase");
        if (
            host == client
            || type.Arity != 0
            || type.DeclaredAccessibility != Accessibility.Public
            || type.ContainingType is not null
        )
        {
            Error(
                Shape,
                type,
                "Contracts must be public, top-level, non-generic interfaces with exactly one role."
            );
            return null;
        }
        if (client)
        {
            INamedTypeSymbol[] relationships = type
                .AllInterfaces.Where(item =>
                    item.OriginalDefinition.MetadataName == "IPlumClientContractBase`1"
                    && item.ContainingAssembly.Name == "Revolbeat.Plum.Core"
                )
                .ToArray();
            if (
                relationships.Length != 1
                || relationships[0].TypeArguments[0] is not INamedTypeSymbol related
                || related.TypeKind != TypeKind.Interface
                || !HasRole(related, "Revolbeat.Plum.Core.IPlumHostContractBase")
            )
                Error(Shape, type, "A client contract must identify one host contract interface.");
        }
        ISymbol[] members = new[] { type }
            .Concat(
                type.AllInterfaces.Where(item =>
                    item.ContainingAssembly.Name != "Revolbeat.Plum.Core"
                )
            )
            .SelectMany(item => item.GetMembers())
            .Distinct(SymbolEqualityComparer.Default)
            .ToArray();
        AttributeData? identity = Attribute(type, ContractAttribute);
        // Empty interface-only authoring remains sufficient for private Host generation.
        if (members.Length == 0 && identity is null)
            return null;
        if (
            identity?.ConstructorArguments.Length != 3
            || identity.ConstructorArguments[0].Value is not string id
            || !ValidId(id)
            || identity.ConstructorArguments[1].Value is not uint version
            || version == 0
            || identity.ConstructorArguments[2].Value is not INamedTypeSymbol context
        )
        {
            Error(
                Identity,
                type,
                "Declare [PlumContract(id, nonzeroVersion, typeof(SourceDeclaredSerializationContext))]."
            );
            return null;
        }
        if (
            context.BaseType?.ToDisplayString() != "MemoryPack.MemoryPackSerializerContext"
            || context.Arity != 0
            || context.IsAbstract
            || context.DeclaredAccessibility != Accessibility.Public
        )
            Error(
                Context,
                type,
                "The serialization context must be a public, non-generic MemoryPackSerializerContext."
            );
        HashSet<ITypeSymbol> roots = new(SymbolEqualityComparer.Default);
        foreach (AttributeData root in context.GetAttributes())
        {
            if (
                root.AttributeClass?.Name == "MemoryPackSerializableAttribute"
                && root.AttributeClass.ContainingNamespace.ToDisplayString() == "MemoryPack"
                && root.AttributeClass.Arity == 1
            )
                roots.Add(root.AttributeClass.TypeArguments[0]);
            else if (
                root.AttributeClass?.ToDisplayString()
                    == "MemoryPack.MemoryPackSerializableAttribute"
                && root.ConstructorArguments.FirstOrDefault().Value is ITypeSymbol rootType
            )
                roots.Add(rootType);
        }
        foreach (ITypeSymbol root in roots)
            ValidatePayload(
                root,
                type,
                Name(context) + " root " + Name(root),
                new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
                new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default),
                0,
                Error
            );
        foreach (AttributeData attribute in context.GetAttributes())
        {
            ValidateFormatter(attribute, type, Error);
            foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
                if (
                    argument.Key == "FormatterType"
                    && argument.Value.Value is INamedTypeSymbol formatter
                )
                {
                    AttributeData? schema = Attribute(
                        formatter,
                        "Revolbeat.Plum.Core.CompilerServices.PlumFormatterSchemaAttribute"
                    );
                    if (
                        schema is not null
                        && schema.ConstructorArguments.Length > 1
                        && !schema.ConstructorArguments[1].IsNull
                    )
                        foreach (TypedConstant dependency in schema.ConstructorArguments[1].Values)
                            if (
                                dependency.Value is ITypeSymbol dependencyType
                                && !roots.Contains(dependencyType)
                            )
                                Error(
                                    Context,
                                    type,
                                    "Declare the opaque formatter dependency "
                                        + Name(dependencyType)
                                        + " as a serializer context root."
                                );
                }
        }
        foreach (ITypeSymbol dependency in PayloadTypes(roots))
        {
            if (
                dependency.ToDisplayString() == "System.Numerics.BigInteger"
                || dependency is INamedTypeSymbol nullable
                    && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            )
            {
                bool mapped = context
                    .GetAttributes()
                    .Any(attribute =>
                        SymbolEqualityComparer.Default.Equals(RootType(attribute), dependency)
                        && attribute.NamedArguments.Any(argument =>
                            argument.Key == "FormatterType"
                            && argument.Value.Value is INamedTypeSymbol formatter
                            && (
                                dependency.ToDisplayString() != "System.Numerics.BigInteger"
                                || formatter.ContainingAssembly.Name != "MemoryPack.Core"
                            )
                        )
                    );
                if (!mapped)
                    Error(
                        Context,
                        type,
                        "Pinned MemoryPack 1.31.0 requires an explicit safe formatter root for "
                            + Name(dependency)
                            + ". Use PlumBigIntegerFormatter for BigInteger and NullableFormatter<T> for nullable values."
                    );
            }
        }
        List<OperationModel> methods = [];
        HashSet<uint> ids = [];
        HashSet<string> signatures = new(StringComparer.Ordinal);
        foreach (ISymbol member in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (
                member is not IMethodSymbol method
                || method.MethodKind != MethodKind.Ordinary
                || method.IsStatic
                || !method.IsAbstract
                || method.DeclaredAccessibility != Accessibility.Public
                || method.Arity != 0
                || method.ReturnsByRef
                || method.ReturnsByRefReadonly
            )
            {
                Error(
                    Method,
                    member,
                    "Only public abstract non-generic instance methods are supported."
                );
                continue;
            }
            ITypeSymbol? result = null;
            string signature =
                method.Name
                + "("
                + string.Join(",", method.Parameters.Select(parameter => Name(parameter.Type)))
                + ")";
            if (!signatures.Add(signature))
                Error(
                    Identity,
                    method,
                    "Conflicting inherited method signatures cannot define separate operations."
                );
            if (
                method.ReturnType is INamedTypeSymbol awaitable
                && awaitable.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
                && (awaitable.Name == "Task" || awaitable.Name == "ValueTask")
                && awaitable.TypeArguments.Length <= 1
            )
                result = awaitable.TypeArguments.FirstOrDefault();
            else
                Error(Method, method, "Return Task, Task<T>, ValueTask, or ValueTask<T>.");
            if (method.Parameters.Any(parameter => parameter.RefKind != RefKind.None))
                Error(Method, method, "ref, out, and in parameters are not supported.");
            IParameterSymbol[] tokens = method
                .Parameters.Where(parameter => IsToken(parameter.Type))
                .ToArray();
            if (
                tokens.Length > 1
                || (
                    tokens.Length == 1
                    && !SymbolEqualityComparer.Default.Equals(method.Parameters.Last(), tokens[0])
                )
            )
                Error(
                    Token,
                    method,
                    "At most one CancellationToken is allowed, as the final parameter."
                );
            AttributeData? operation = Attribute(method, OperationAttribute);
            if (
                operation?.ConstructorArguments.FirstOrDefault().Value is not uint op
                || op == 0
                || !ids.Add(op)
            )
            {
                Error(
                    Identity,
                    method,
                    "Every operation needs a unique nonzero [PlumOperation(id)], including inherited operations."
                );
                continue;
            }
            foreach (
                ITypeSymbol root in method
                    .Parameters.Where(parameter => !IsToken(parameter.Type))
                    .Select(parameter => parameter.Type)
                    .Concat(result is null ? [] : new[] { result })
            )
            {
                if (!roots.Contains(root))
                    Error(
                        Context,
                        method,
                        $"Declare {Name(root)} as an explicit serialization context root."
                    );
                ValidatePayload(
                    root,
                    method,
                    Name(type) + "." + method.Name,
                    new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),
                    new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default),
                    0,
                    Error
                );
            }
            methods.Add(new(method, op, result, tokens.Length == 1));
        }
        return invalid
            ? null
            : new(type, id, version, context, methods.OrderBy(method => method.Id).ToList());
    }

    private static bool ValidId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.IndexOf('\0') >= 0)
            return false;
        try
        {
            return new UTF8Encoding(false, true).GetByteCount(id) <= 1024;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static readonly HashSet<string> Scalars = new(StringComparer.Ordinal)
    {
        "System.Half",
        "System.Int128",
        "System.UInt128",
        "System.Guid",
        "System.Text.Rune",
        "System.Numerics.BigInteger",
        "System.DateTime",
        "System.DateTimeOffset",
        "System.DateOnly",
        "System.TimeOnly",
        "System.TimeSpan",
        "System.Uri",
        "System.Version",
        "System.Text.StringBuilder",
        "System.Collections.BitArray",
        "System.Globalization.CultureInfo",
        "System.TimeZoneInfo",
        "System.Numerics.Complex",
        "System.Numerics.Matrix3x2",
        "System.Numerics.Matrix4x4",
        "System.Numerics.Plane",
        "System.Numerics.Quaternion",
    };
    private static readonly HashSet<string> Containers = new(StringComparer.Ordinal)
    {
        "System.Nullable<T>",
        "System.Memory<T>",
        "System.ReadOnlyMemory<T>",
        "System.ArraySegment<T>",
        "System.Buffers.ReadOnlySequence<T>",
        "System.Collections.Generic.List<T>",
        "System.Collections.Generic.Dictionary<TKey, TValue>",
        "System.Collections.Generic.KeyValuePair<TKey, TValue>",
        "System.Collections.Generic.HashSet<T>",
        "System.Collections.Generic.Queue<T>",
        "System.Collections.Generic.Stack<T>",
        "System.Collections.Generic.LinkedList<T>",
        "System.Collections.Generic.SortedSet<T>",
        "System.Collections.Generic.SortedDictionary<TKey, TValue>",
        "System.Collections.Generic.SortedList<TKey, TValue>",
        "System.Collections.Generic.IEnumerable<T>",
        "System.Collections.Generic.ICollection<T>",
        "System.Collections.Generic.IList<T>",
        "System.Collections.Generic.IReadOnlyCollection<T>",
        "System.Collections.Generic.IReadOnlyList<T>",
        "System.Collections.Generic.IDictionary<TKey, TValue>",
        "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>",
        "System.Collections.Generic.ISet<T>",
        "System.Collections.ObjectModel.Collection<T>",
        "System.Collections.ObjectModel.ReadOnlyCollection<T>",
        "System.Collections.ObjectModel.ObservableCollection<T>",
        "System.Collections.Concurrent.ConcurrentBag<T>",
        "System.Collections.Concurrent.ConcurrentQueue<T>",
        "System.Collections.Concurrent.ConcurrentStack<T>",
        "System.Collections.Concurrent.ConcurrentDictionary<TKey, TValue>",
        "System.Collections.Immutable.ImmutableArray<T>",
        "System.Collections.Immutable.ImmutableList<T>",
        "System.Collections.Immutable.ImmutableHashSet<T>",
        "System.Collections.Immutable.ImmutableDictionary<TKey, TValue>",
        "System.Collections.Immutable.IImmutableList<T>",
        "System.Collections.Immutable.IImmutableSet<T>",
        "System.Collections.Immutable.IImmutableDictionary<TKey, TValue>",
    };

    private static void ValidatePayload(
        ITypeSymbol type,
        ISymbol origin,
        string path,
        HashSet<ITypeSymbol> visited,
        HashSet<INamedTypeSymbol> expanding,
        int depth,
        Action<DiagnosticDescriptor, ISymbol, string> error
    )
    {
        if (!visited.Add(type))
            return;
        if (IsToken(type))
        {
            error(
                Token,
                origin,
                path + ": CancellationToken is invocation metadata, not serialized data."
            );
            return;
        }
        if (depth > 64)
        {
            error(Payload, origin, path + ": payload graph exceeds the supported depth.");
            return;
        }
        if (type is IArrayTypeSymbol array)
        {
            if (array.Rank > 4)
                error(Payload, origin, path + ": arrays above rank four are unsupported.");
            ValidatePayload(
                array.ElementType,
                origin,
                path + "[]",
                visited,
                expanding,
                depth + 1,
                error
            );
            return;
        }
        if (
            type is not INamedTypeSymbol named
            || named.IsRefLikeType
            || type.TypeKind is TypeKind.Delegate or TypeKind.Error
            || IsToken(type)
            || type.SpecialType
                is SpecialType.System_Object
                    or SpecialType.System_IntPtr
                    or SpecialType.System_UIntPtr
        )
        {
            error(Payload, origin, path + ": unsupported payload " + Name(type));
            return;
        }
        if (
            named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
            || HasRole(named, "Revolbeat.Plum.Core.IPlumHostContractBase")
            || HasRole(named, "Revolbeat.Plum.Core.IPlumClientContractBase")
        )
        {
            error(
                Payload,
                origin,
                path + ": awaitables and contract capabilities cannot be serialized."
            );
            return;
        }
        if (type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_String)
            return;
        if (
            named.TypeKind == TypeKind.Enum
            || Scalars.Contains(named.ToDisplayString())
            || named.ContainingNamespace.ToDisplayString() == "System.Numerics"
                && named.Name.StartsWith("Vector", StringComparison.Ordinal)
        )
            return;
        string definition = named.OriginalDefinition.ToDisplayString();
        bool container =
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            || Containers.Contains(definition)
            || named.IsTupleType
            || named.ContainingNamespace.ToDisplayString() == "System"
                && (named.Name == "ValueTuple" || named.Name == "Tuple");
        if (!container && Attribute(named, "MemoryPack.MemoryPackableAttribute") is null)
        {
            error(
                Packable,
                origin,
                path + ": custom type " + Name(named) + " needs [MemoryPackable]."
            );
            return;
        }
        if (!container && !expanding.Add(named.OriginalDefinition))
        {
            error(Payload, origin, path + ": expanding generic payload graph.");
            return;
        }
        foreach (ITypeSymbol argument in named.TypeArguments)
            ValidatePayload(
                argument,
                origin,
                path + "<argument>",
                visited,
                expanding,
                depth + 1,
                error
            );
        if (!container)
        {
            AttributeData? packable = Attribute(named, "MemoryPack.MemoryPackableAttribute");
            if (
                packable is not null
                && packable.ConstructorArguments.Length > 0
                && packable.ConstructorArguments[0].Type is INamedTypeSymbol mode
            )
                foreach (IFieldSymbol field in mode.GetMembers().OfType<IFieldSymbol>())
                    if (
                        field.Name is "NoGenerate" or "CircularReference"
                        && Equals(field.ConstantValue, packable.ConstructorArguments[0].Value)
                    )
                        error(
                            Payload,
                            origin,
                            path
                                + ": NoGenerate and circular-reference serialization modes are unsupported."
                        );
            foreach (AttributeData attribute in named.GetAttributes())
            {
                ValidateFormatter(attribute, origin, error);
                INamedTypeSymbol? unionCase = UnionCase(attribute, named);
                if (unionCase is not null)
                    ValidatePayload(
                        unionCase,
                        origin,
                        path + "<union case>",
                        visited,
                        expanding,
                        depth + 1,
                        error
                    );
            }
            foreach (ISymbol member in SerializedMembers(named))
            {
                ITypeSymbol? memberType = member is IPropertySymbol property
                    ? property.Type
                    : (member as IFieldSymbol)?.Type;
                if (memberType is not null)
                    ValidatePayload(
                        memberType,
                        origin,
                        path + "." + member.Name,
                        visited,
                        expanding,
                        depth + 1,
                        error
                    );
            }
            expanding.Remove(named.OriginalDefinition);
        }
    }

    internal static INamedTypeSymbol? UnionCase(AttributeData attribute, INamedTypeSymbol owner)
    {
        if (
            attribute.AttributeClass?.ToDisplayString() != "MemoryPack.MemoryPackUnionAttribute"
            || attribute.NamedArguments.Any(argument => argument.Key == "FormatterType")
            || attribute.ConstructorArguments.Length < 2
            || attribute.ConstructorArguments[1].Value is not INamedTypeSymbol type
        )
            return null;
        if (!type.IsUnboundGenericType)
            return type;
        return type.Arity == owner.TypeArguments.Length
            ? type.OriginalDefinition.Construct(owner.TypeArguments.ToArray())
            : null;
    }

    private static ITypeSymbol? RootType(AttributeData attribute) =>
        attribute.AttributeClass?.Name != "MemoryPackSerializableAttribute" ? null
        : attribute.AttributeClass.Arity == 1 ? attribute.AttributeClass.TypeArguments[0]
        : attribute.ConstructorArguments.FirstOrDefault().Value as ITypeSymbol;

    private static IEnumerable<ITypeSymbol> PayloadTypes(IEnumerable<ITypeSymbol> roots)
    {
        HashSet<ITypeSymbol> visited = new(SymbolEqualityComparer.Default);
        Stack<ITypeSymbol> pending = new(roots);
        while (pending.Count != 0 && visited.Count < 4096)
        {
            ITypeSymbol type = pending.Pop();
            if (!visited.Add(type))
                continue;
            yield return type;
            if (type is IArrayTypeSymbol array)
                pending.Push(array.ElementType);
            if (type is not INamedTypeSymbol named)
                continue;
            foreach (ITypeSymbol argument in named.TypeArguments)
                pending.Push(argument);
            if (Attribute(named, "MemoryPack.MemoryPackableAttribute") is null)
                continue;
            foreach (ISymbol member in SerializedMembers(named))
                if (member is IPropertySymbol property)
                    pending.Push(property.Type);
                else if (member is IFieldSymbol field)
                    pending.Push(field.Type);
            foreach (AttributeData attribute in named.GetAttributes())
                if (UnionCase(attribute, named) is INamedTypeSymbol unionCase)
                    pending.Push(unionCase);
        }
    }

    private static void ValidateFormatter(
        AttributeData attribute,
        ISymbol origin,
        Action<DiagnosticDescriptor, ISymbol, string> error
    )
    {
        foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
            if (
                argument.Key == "FormatterType"
                && argument.Value.Value is INamedTypeSymbol formatter
                && formatter.ContainingAssembly.Name != "MemoryPack.Core"
                && (
                    Attribute(
                        formatter,
                        "Revolbeat.Plum.Core.CompilerServices.PlumFormatterSchemaAttribute"
                    )
                        ?.ConstructorArguments.FirstOrDefault()
                        .Value
                        is not uint version
                    || version == 0
                )
            )
                error(
                    Context,
                    origin,
                    "Opaque formatter "
                        + Name(formatter)
                        + " needs a nonzero [PlumFormatterSchema(version)] and explicit dependency roots in the serializer context."
                );
    }

    internal static IEnumerable<ISymbol> SerializedMembers(INamedTypeSymbol type)
    {
        List<ISymbol> members = [];
        Stack<INamedTypeSymbol> hierarchy = new();
        for (
            INamedTypeSymbol? current = type;
            current is not null && current.SpecialType != SpecialType.System_Object;
            current = current.BaseType
        )
            hierarchy.Push(current);
        foreach (INamedTypeSymbol current in hierarchy)
        foreach (ISymbol member in current.GetMembers())
        {
            if (
                member.IsStatic
                || member.IsImplicitlyDeclared
                || member is not (IPropertySymbol or IFieldSymbol)
            )
                continue;
            if (
                Attribute(member, "MemoryPack.MemoryPackIgnoreAttribute") is not null
                && !type.IsUnmanagedType
            )
                continue;
            if (
                member.DeclaredAccessibility == Accessibility.Public
                || Attribute(member, "MemoryPack.MemoryPackIncludeAttribute") is not null
                || type.IsUnmanagedType
            )
                members.Add(member);
        }
        return members.OrderBy(member =>
            Attribute(member, "MemoryPack.MemoryPackOrderAttribute")
                ?.ConstructorArguments.FirstOrDefault()
                .Value as int?
            ?? int.MaxValue
        );
    }
}
