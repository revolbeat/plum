using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Revolbeat.Plum.SourceGenerator.Analysis;

internal sealed class ClientModel(
    INamedTypeSymbol type,
    INamedTypeSymbol host,
    INamedTypeSymbol contract
)
{
    public INamedTypeSymbol Type { get; } = type;
    public INamedTypeSymbol Host { get; } = host;
    public INamedTypeSymbol Contract { get; } = contract;
}

internal static class ClientDiscovery
{
    internal static readonly DiagnosticDescriptor InvalidClient = new(
        "PLUM008",
        "Invalid Plum client implementation",
        "{0}",
        "Plum",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A loader needs one partial client class and one unambiguous host contract."
    );

    internal static IReadOnlyList<ClientModel> Analyze(
        Compilation compilation,
        Action<Diagnostic> report,
        CancellationToken cancellationToken
    )
    {
        var marker = compilation.GetTypeByMetadataName(
            "Revolbeat.Plum.Core.IPlumClientContractBase"
        );
        var genericMarker = compilation.GetTypeByMetadataName(
            "Revolbeat.Plum.Core.IPlumClientContractBase`1"
        );
        var hostMarker = compilation.GetTypeByMetadataName(
            "Revolbeat.Plum.Core.IPlumHostContractBase"
        );
        var models = new List<ClientModel>();
        if (
            marker is null
            || genericMarker is null
            || hostMarker is null
            || marker.ContainingAssembly.Identity.Name != "Revolbeat.Plum.Core"
        )
            return models;

        bool IsMarker(INamedTypeSymbol symbol) =>
            SymbolEqualityComparer.Default.Equals(symbol, marker)
            || SymbolEqualityComparer.Default.Equals(symbol.OriginalDefinition, genericMarker);
        var clients = Types(compilation.Assembly.GlobalNamespace)
            .Where(type =>
                type.TypeKind != TypeKind.Interface
                && !type.IsAbstract
                && !type.GetAttributes()
                    .Any(attribute =>
                        attribute.AttributeClass?.ToDisplayString()
                            == "System.CodeDom.Compiler.GeneratedCodeAttribute"
                        && attribute.ConstructorArguments.FirstOrDefault().Value as string
                            == "Revolbeat.Plum.SourceGenerator"
                    )
                && type.AllInterfaces.Any(IsMarker)
            )
            .ToArray();

        foreach (var client in clients)
        {
            cancellationToken.ThrowIfCancellationRequested();
            void Error(string message) =>
                report(
                    Diagnostic.Create(
                        InvalidClient,
                        client.Locations.FirstOrDefault(location => location.IsInSource),
                        message
                    )
                );

            if (clients.Length != 1)
            {
                Error(
                    "A loader assembly may declare only one concrete Plum client implementation."
                );
                continue;
            }
            if (
                client.TypeKind != TypeKind.Class
                || client.IsFileLocal
                || client.Arity != 0
                || client.ContainingType is not null
                || client.DeclaringSyntaxReferences.Any(reference =>
                    reference.GetSyntax(cancellationToken) is not ClassDeclarationSyntax declaration
                    || !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
                )
            )
            {
                Error(
                    "A Plum client must be a non-generic, top-level partial class that is not file-local."
                );
                continue;
            }
            var relationships = client
                .AllInterfaces.Where(symbol =>
                    SymbolEqualityComparer.Default.Equals(symbol.OriginalDefinition, genericMarker)
                )
                .ToArray();
            if (
                relationships.Length != 1
                || relationships[0].TypeArguments[0] is not INamedTypeSymbol host
                || host.TypeKind != TypeKind.Interface
                || SymbolEqualityComparer.Default.Equals(host, hostMarker)
                || !host.AllInterfaces.Contains(hostMarker, SymbolEqualityComparer.Default)
                || client.AllInterfaces.Contains(hostMarker, SymbolEqualityComparer.Default)
            )
            {
                Error(
                    "A Plum client must identify exactly one host contract interface through IPlumClientContractBase<THost>."
                );
                continue;
            }
            var contracts = client
                .AllInterfaces.Where(symbol =>
                    !IsMarker(symbol) && symbol.AllInterfaces.Any(IsMarker)
                )
                .ToArray();
            var leaves = contracts
                .Where(contract =>
                    !contracts.Any(other =>
                        other.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default)
                    )
                )
                .ToArray();
            if (leaves.Length != 1 || leaves[0].Arity != 0)
            {
                Error(
                    "A Plum client must implement one non-generic exported client contract interface."
                );
                continue;
            }
            if (
                SelfAndBases(client)
                    .Any(type =>
                        type.GetMembers()
                            .Any(member =>
                                (member.Name is "Host" or "__plumHost" or "__PlumBindHost")
                                && !member
                                    .GetAttributes()
                                    .Any(attribute =>
                                        attribute.AttributeClass?.ToDisplayString()
                                            == "System.CodeDom.Compiler.GeneratedCodeAttribute"
                                        && attribute.ConstructorArguments.Length == 2
                                        && attribute.ConstructorArguments[0].Value as string
                                            == "Revolbeat.Plum.SourceGenerator"
                                    )
                            )
                    )
            )
            {
                Error(
                    "Host, __plumHost, and __PlumBindHost are reserved generated client members."
                );
                continue;
            }
            if (
                client.InstanceConstructors.Any(constructor =>
                    constructor.Parameters.Any(parameter =>
                        SymbolEqualityComparer.Default.Equals(parameter.Type, host)
                    )
                )
            )
            {
                Error(
                    "The host proxy is generated and bound after construction; remove the host contract constructor parameter."
                );
                continue;
            }
            if (
                ContractAnalysis.Attribute(
                    leaves[0],
                    "Revolbeat.Plum.Core.CompilerServices.PlumContractAttribute"
                )
                    is not null
                && !client.InstanceConstructors.Any(constructor =>
                    constructor.Parameters.Length == 0
                    && constructor.DeclaredAccessibility
                        is Accessibility.Public
                            or Accessibility.Internal
                            or Accessibility.ProtectedOrInternal
                )
            )
            {
                Error(
                    "Generated bootstrap activation requires an accessible parameterless client constructor."
                );
                continue;
            }
            var bootstrap = compilation.Assembly.GetTypeByMetadataName(
                "Revolbeat.Plum.Generated.PlumBootstrap"
            );
            if (
                bootstrap is not null
                && !bootstrap
                    .GetAttributes()
                    .Any(attribute =>
                        attribute.AttributeClass?.ToDisplayString()
                        == "System.CodeDom.Compiler.GeneratedCodeAttribute"
                    )
            )
            {
                Error(
                    "Revolbeat.Plum.Generated.PlumBootstrap is reserved for the generated loader entry point."
                );
                continue;
            }
            models.Add(new(client, host, leaves[0]));
        }
        return models;
    }

    private static IEnumerable<INamedTypeSymbol> SelfAndBases(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
            yield return current;
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol scope)
    {
        var members = scope is INamespaceSymbol space
            ? space.GetMembers().Cast<ISymbol>()
            : scope.GetTypeMembers();
        foreach (var member in members)
        {
            if (member is INamedTypeSymbol type)
            {
                yield return type;
                foreach (var nested in Types(type))
                    yield return nested;
            }
            else if (member is INamespaceSymbol child)
                foreach (var nested in Types(child))
                    yield return nested;
        }
    }
}
