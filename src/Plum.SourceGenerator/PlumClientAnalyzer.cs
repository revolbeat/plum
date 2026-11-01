using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Revolbeat.Plum.SourceGenerator.Analysis;

namespace Revolbeat.Plum.SourceGenerator;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PlumClientAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [
            ClientDiscovery.InvalidClient,
            ContractAnalysis.Shape,
            ContractAnalysis.Method,
            ContractAnalysis.Token,
            ContractAnalysis.Payload,
            ContractAnalysis.Packable,
            ContractAnalysis.Identity,
            ContractAnalysis.Context,
        ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(analysis =>
        {
            ClientDiscovery.Analyze(
                analysis.Compilation,
                analysis.ReportDiagnostic,
                analysis.CancellationToken
            );
            ContractAnalysis.Analyze(
                analysis.Compilation,
                analysis.ReportDiagnostic,
                analysis.CancellationToken
            );
        });
    }
}
