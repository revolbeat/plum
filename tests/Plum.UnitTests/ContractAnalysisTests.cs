using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.SourceGenerator;

namespace Plum.UnitTests;

public sealed class ContractAnalysisTests
{
    private static readonly CSharpParseOptions Options = new(LanguageVersion.Preview);
    private static readonly MetadataReference[] References = (
        (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
        ?? throw new InvalidOperationException()
    )
        .Split(Path.PathSeparator)
        .Append(typeof(IPlumHostContractBase).Assembly.Location)
        .Append(typeof(MemoryPack.MemoryPackSerializerContext).Assembly.Location)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using MemoryPack;
        using Revolbeat.Plum.Core;
        using Revolbeat.Plum.Core.CompilerServices;
        namespace Protocol;
        [MemoryPackSerializable<string>]
        [MemoryPackSerializable<int>]
        [MemoryPackSerializable<Payload>]
        public partial class Serialization : MemoryPackSerializerContext { }
        [MemoryPackable] public partial record Payload(string Text);
        [PlumContract("host", 1, typeof(Serialization))]
        public interface IHost : IPlumHostContractBase { }
        """;

    [TestCase("[PlumOperation(1)] string Read();", "PLUM002")]
    [TestCase("[PlumOperation(1)] Task<T> Read<T>();", "PLUM002")]
    [TestCase("[PlumOperation(1)] Task Read(ref int value);", "PLUM002")]
    [TestCase("string Name { get; }", "PLUM002")]
    [TestCase("[PlumOperation(1)] Task Read(CancellationToken token, string value);", "PLUM003")]
    [TestCase(
        "[PlumOperation(1)] Task Read(CancellationToken first, CancellationToken second);",
        "PLUM003"
    )]
    [TestCase("[PlumOperation(1)] Task<object> Read();", "PLUM004")]
    [TestCase("[PlumOperation(1)] Task<nint> Read();", "PLUM004")]
    [TestCase("Task<string> Read();", "PLUM006")]
    [TestCase(
        "[PlumOperation(1)] Task<string> Read(); [PlumOperation(1)] Task<int> Other();",
        "PLUM006"
    )]
    [TestCase("[PlumOperation(1)] Task<DateTime> Read();", "PLUM007")]
    public async Task MarkerContractsDiagnoseInvalidMethodDataAndIdentity(
        string member,
        string expected
    )
    {
        CSharpCompilation compilation = Compile(Header + Contract(member));
        ImmutableArray<Diagnostic> diagnostics = await compilation
            .WithAnalyzers([new PlumClientAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.That(diagnostics.Select(diagnostic => diagnostic.Id), Does.Contain(expected));
        GeneratorDriver generator = CSharpGeneratorDriver.Create(
            [new PlumClientGenerator().AsSourceGenerator()],
            parseOptions: Options
        );
        generator.RunGeneratorsAndUpdateCompilation(
            compilation,
            out _,
            out ImmutableArray<Diagnostic> generatedDiagnostics
        );
        Assert.That(
            generatedDiagnostics.Select(diagnostic => diagnostic.Id),
            Does.Contain(expected)
        );
    }

    [Test]
    public async Task InheritedOperationsAndFinalOptionalTokenAreAccepted()
    {
        CSharpCompilation compilation = Compile(
            Header
                + """
                public interface IBase { [PlumOperation(1)] Task<string> Read(CancellationToken token = default); }
                [PlumContract("client", 1, typeof(Serialization))]
                public interface IClient : IBase, IPlumClientContractBase<IHost>
                { [PlumOperation(2)] ValueTask<Payload> Echo(Payload request); }
                """
        );
        ImmutableArray<Diagnostic> diagnostics = await compilation
            .WithAnalyzers([new PlumClientAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.That(diagnostics, Is.Empty);
    }

    [Test]
    public async Task UnannotatedCustomPayloadAndHiddenTokenAreRejected()
    {
        string source = Header.Replace(
            "[MemoryPackable] public partial record Payload(string Text);",
            "public record Payload(CancellationToken Token);"
        );
        ImmutableArray<Diagnostic> diagnostics = await Compile(
                source + Contract("[PlumOperation(1)] Task<Payload> Read();")
            )
            .WithAnalyzers([new PlumClientAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.That(diagnostics.Select(diagnostic => diagnostic.Id), Does.Contain("PLUM005"));
        source = source.Replace(
            "public record Payload(CancellationToken Token);",
            "[MemoryPackable] public partial record Payload(CancellationToken Token);"
        );
        diagnostics = await Compile(source + Contract("[PlumOperation(1)] Task<Payload> Read();"))
            .WithAnalyzers([new PlumClientAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.That(diagnostics.Select(diagnostic => diagnostic.Id), Does.Contain("PLUM003"));
        Assert.That(
            diagnostics.Any(diagnostic =>
                diagnostic.GetMessage().Contains(".Token", StringComparison.Ordinal)
            ),
            Is.True
        );
    }

    [Test]
    public void ManifestIgnoresMethodDeclarationOrderButDetectsDtoSchemaChanges()
    {
        string first = "[PlumOperation(1)] Task<Payload> First();";
        string second = "[PlumOperation(2)] Task<int> Second();";
        string baseline = Fingerprint(Header + Contract(first + second));
        Assert.That(Fingerprint(Header + Contract(second + first)), Is.EqualTo(baseline));
        Assert.That(
            Fingerprint(
                Header.Replace(
                    "record Payload(string Text)",
                    "record Payload(string Text, int Count)"
                ) + Contract(first + second)
            ),
            Is.Not.EqualTo(baseline)
        );
    }

    [Test]
    [TestCase("empty")]
    [TestCase("null_character")]
    [TestCase("invalid_utf16")]
    public async Task ContractIdentityRejectsInvalidText(string partition)
    {
        string id = partition switch
        {
            "empty" => "",
            "null_character" => "\\0",
            _ => "\\uD800",
        };
        string source =
            Header
            + Contract("[PlumOperation(1)] Task<string> Read();")
                .Replace("\"client\"", "\"" + id + "\"");
        ImmutableArray<Diagnostic> diagnostics = await Compile(source)
            .WithAnalyzers([new PlumClientAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.That(diagnostics.Select(diagnostic => diagnostic.Id), Does.Contain("PLUM006"));
    }

    [Test]
    public async Task PinnedSerializerRequiresSafeBigIntegerAndNullableMappings()
    {
        foreach (string memberType in new[] { "System.Numerics.BigInteger", "int?" })
        {
            string source = Header.Replace(
                "record Payload(string Text)",
                "record Payload(" + memberType + " Value)"
            );
            ImmutableArray<Diagnostic> diagnostics = await Compile(
                    source + Contract("[PlumOperation(1)] Task<Payload> Read();")
                )
                .WithAnalyzers([new PlumClientAnalyzer()])
                .GetAnalyzerDiagnosticsAsync();
            Assert.That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id == "PLUM007")
                    .Any(diagnostic =>
                        diagnostic
                            .GetMessage()
                            .Contains("explicit safe formatter root", StringComparison.Ordinal)
                    ),
                Is.True
            );
        }
    }

    [Test]
    public void GeneratedProxyUsesTypedContextAndAvoidsParameterNameCollisions()
    {
        string source = Generated(
            Header
                + Contract(
                    "[PlumOperation(1)] Task<Payload> Echo(Payload request, CancellationToken token = default);"
                )
        );
        Assert.That(source, Does.Contain("GetTypeInfo<global::Protocol.Payload>()"));
        Assert.That(source, Does.Contain("__plumArg0"));
        Assert.That(source, Does.Contain("endpoint.InvokeSegmentsAsync(1u"));
        Assert.That(source, Does.Not.Contain("Serialize(typeof("));
    }

    private static string Contract(string methods) =>
        "[PlumContract(\"client\", 1, typeof(Serialization))] public interface IClient : IPlumClientContractBase<IHost> { "
        + methods
        + " }";

    private static CSharpCompilation Compile(string source) =>
        CSharpCompilation.Create(
            "ContractAnalysisFixture",
            [CSharpSyntaxTree.ParseText(source, Options)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

    private static string Generated(string source)
    {
        GeneratorDriver generator = CSharpGeneratorDriver.Create(
            [new PlumClientGenerator().AsSourceGenerator()],
            parseOptions: Options
        );
        generator = generator.RunGeneratorsAndUpdateCompilation(
            Compile(source),
            out _,
            out ImmutableArray<Diagnostic> diagnostics
        );
        Assert.That(diagnostics, Is.Empty);
        return string.Join(
            Environment.NewLine,
            generator.GetRunResult().GeneratedTrees.Select(tree => tree.ToString())
        );
    }

    private static string Fingerprint(string source)
    {
        Match fingerprint = Regex.Match(Generated(source), "[A-F0-9]{64}");
        Assert.That(fingerprint.Success, Is.True);
        return fingerprint.Value;
    }
}
